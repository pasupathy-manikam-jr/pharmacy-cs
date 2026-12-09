using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pharmacy.Database;

namespace Pharmacy.EInvoice;

/// LHDN's MyInvois API (the PHP `JianniusDriver`): OAuth client-credentials token, document submission, details, cancel,
/// search. Only unsigned UBL JSON v1.0 documents (sandbox) are built: XAdES signing is not ported, so a setting that
/// needs signing is refused. Covered only by tests against a fake HttpMessageHandler, never run against LHDN.
public sealed partial class MyInvoisDriver(EInvoiceSecrets secrets, TimeProvider time, HttpMessageHandler handler) : IEInvoiceDriver
{
    public const string SandboxUrl = "https://preprod-api.myinvois.hasil.gov.my";
    public const string ProductionUrl = "https://api.myinvois.hasil.gov.my";

    readonly HttpClient http = new(handler) { Timeout = TimeSpan.FromSeconds(60) };
    readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Expires)> tokens = new();

    public static string BaseUrl(EInvoiceSetting setting) => setting.Environment == EInvoiceEnvironment.Production ? ProductionUrl : SandboxUrl;

    public IReadOnlyList<string> Validate(Document document) => [];

    public async Task<SubmitResult> Submit(EInvoiceSetting setting, Document document)
    {
        if (!setting.Unsigned || setting.Environment != EInvoiceEnvironment.Sandbox)
            throw new EInvoiceException("Signed e-invoices are not supported on this server. Use sandbox settings marked unsigned.");

        var json = Ubl(document).ToJsonString();
        var response = await Call(setting, HttpMethod.Post, "documentsubmissions", new JsonObject
        {
            ["documents"] = new JsonArray(new JsonObject
            {
                ["format"] = "JSON",
                ["document"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(json)),
                ["documentHash"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json))),
                ["codeNumber"] = document.Number,
            }),
        });
        // 422 = duplicate submission: an earlier identical request got through; FindExisting recovers it on retry.
        if (response.StatusCode == HttpStatusCode.UnprocessableEntity) response.EnsureSuccessStatusCode();

        var body = await Body(response);
        if (body?["acceptedDocuments"]?[0] is { } accepted)
            return new SubmitResult(true, (string?)body["submissionUid"], (string?)accepted["uuid"], Raw: body);
        return new SubmitResult(false, Errors: Errors(body?["rejectedDocuments"]?[0]?["error"] ?? body?["error"] ?? body), Raw: body);
    }

    public async Task<StatusResult> Status(EInvoiceSetting setting, string uuid)
    {
        var response = await Call(setting, HttpMethod.Get, $"documents/{Uri.EscapeDataString(uuid)}/details");
        // LHDN answers 404 for a few seconds after accepting a submission, until the document is indexed.
        if (response.StatusCode == HttpStatusCode.NotFound) return new StatusResult(EInvoice.Status.Submitted, Raw: await Body(response));
        response.EnsureSuccessStatusCode();

        var body = await Body(response);
        var errors = (body?["validationResults"]?["validationSteps"] as JsonArray ?? [])
            .Where(step => (string?)step?["status"] == "Invalid").SelectMany(step => Errors(step?["error"])).ToList();
        var status = ((string?)body?["status"])?.ToLowerInvariant() switch
        {
            EInvoice.Status.Valid => EInvoice.Status.Valid,
            EInvoice.Status.Invalid => EInvoice.Status.Invalid,
            EInvoice.Status.Cancelled => EInvoice.Status.Cancelled,
            _ => EInvoice.Status.Submitted,
        };
        DateTime? validatedAt = DateTimeOffset.TryParse((string?)body?["dateTimeValidated"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            ? Clock.ToLocal(at.UtcDateTime) : null;
        return new StatusResult(status, (string?)body?["longId"] is { Length: > 0 } longId ? longId : null, validatedAt, errors, body);
    }

    public async Task<JsonNode?> Cancel(EInvoiceSetting setting, string uuid, string reason)
    {
        var response = await Call(setting, HttpMethod.Put, $"documents/state/{Uri.EscapeDataString(uuid)}/state",
            new JsonObject { ["status"] = "cancelled", ["reason"] = reason });
        var body = await Body(response);
        if (!response.IsSuccessStatusCode)
            throw new EInvoiceException("LHDN refused the cancellation: " + string.Join("; ", Errors(body?["error"] ?? body)));
        return body;
    }

    public async Task<string?> FindExisting(EInvoiceSetting setting, Document document)
    {
        var issued = Clock.ToUtc(document.IssuedAt);
        var query = string.Join("&", new Dictionary<string, string>
        {
            ["issueDateFrom"] = issued.AddDays(-1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["issueDateTo"] = issued.AddDays(1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ["invoiceDirection"] = "Sent",
            ["searchQuery"] = document.Number,
            ["pageSize"] = "100",
        }.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        var response = await Call(setting, HttpMethod.Get, $"documents/search?{query}");
        response.EnsureSuccessStatusCode();
        var match = ((await Body(response))?["result"] as JsonArray ?? []).FirstOrDefault(d =>
            (string?)d?["internalId"] == document.Number && (string?)d?["status"] is "Valid" or "Submitted");
        return (string?)match?["uuid"];
    }

    async Task<HttpResponseMessage> Call(EInvoiceSetting setting, HttpMethod method, string uri, JsonObject? body = null)
    {
        async Task<HttpResponseMessage> Send(string token)
        {
            var request = new HttpRequestMessage(method, $"{BaseUrl(setting)}/api/v1.0/{uri}") { Content = body is null ? null : JsonContent.Create(body) };
            request.Headers.Authorization = new("Bearer", token);
            return await http.SendAsync(request);
        }

        var response = await Send(await Token(setting));
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            // A revoked or early-expired token: drop it and retry exactly once with a fresh one.
            tokens.TryRemove(TokenKey(setting), out _);
            response = await Send(await Token(setting));
        }
        // Auth, rate limit and server errors are transport problems: throw.
        if ((int)response.StatusCode >= 500 || response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests)
            response.EnsureSuccessStatusCode();
        return response;
    }

    static string TokenKey(EInvoiceSetting setting) => $"{setting.Id}|{setting.Environment}";

    async Task<string> Token(EInvoiceSetting setting)
    {
        if (tokens.TryGetValue(TokenKey(setting), out var cached) && cached.Expires > time.GetUtcNow()) return cached.Token;

        var clientId = secrets.Unprotect(setting.ClientId);
        var clientSecret = secrets.Unprotect(setting.ClientSecret);
        if (clientId == "" || clientSecret == "") throw new EInvoiceException("Missing MyInvois client ID / client secret.");

        var response = await http.PostAsync($"{BaseUrl(setting)}/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["grant_type"] = "client_credentials",
            ["scope"] = "InvoicingAPI",
        }));
        if ((int)response.StatusCode is >= 400 and < 500)
        {
            var code = (await Body(response))?["error"] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
            throw new EInvoiceException(code == "invalid_client"
                ? "MyInvois rejected the API credentials. Check that the MyInvois Client ID and Client Secret are correct and match the selected environment (production vs sandbox)."
                : $"MyInvois authentication failed ({code ?? $"HTTP {(int)response.StatusCode}"}). Please try again or contact support.");
        }
        response.EnsureSuccessStatusCode();
        var json = await Body(response);
        var token = (string?)json?["access_token"] ?? throw new EInvoiceException("MyInvois returned no access token.");
        // LHDN tokens last an hour; refresh five minutes early.
        var lifetime = Math.Max(60, ((int?)json?["expires_in"] ?? 3600) - 300);
        tokens[TokenKey(setting)] = (token, time.GetUtcNow().AddSeconds(lifetime));
        return token;
    }

    static async Task<JsonNode?> Body(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        try
        {
            return text == "" ? null : JsonNode.Parse(text);
        }
        catch (System.Text.Json.JsonException)
        {
            return JsonValue.Create(text);
        }
    }

    /// Flatten LHDN's nested {message|error, details|innerError} error shapes into readable lines.
    static List<string> Errors(JsonNode? error)
    {
        if (error is null) return [];
        if (error is JsonValue) return [error.ToString()];
        if (error is JsonArray list) return [.. list.SelectMany(Errors)];
        if ((error["details"] ?? error["innerError"]) is JsonArray { Count: > 0 } children) return [.. children.SelectMany(Errors)];
        var message = error["message"] ?? error["error"];
        var target = error["propertyPath"] ?? error["target"];
        return message is JsonValue ? [(target is JsonValue ? $"{target}: " : "") + message] : [error.ToJsonString()];
    }

    // ---- UBL 2.1 JSON, document version 1.0 (unsigned), as jiannius/myinvois `UBL::build` lays it out ----

    /// `[{ "_": value, ...attributes }]`, UBL JSON's shape for every leaf.
    static JsonArray V(object? value, params (string Key, string Value)[] attributes)
    {
        var leaf = new JsonObject { ["_"] = JsonValue.Create(value) };
        foreach (var (key, attribute) in attributes) leaf[key] = attribute;
        return [leaf];
    }

    static JsonArray One(JsonObject node) => [node];

    static JsonArray Amount(decimal value, string currency) => V(value, ("currencyID", currency));

    public static JsonObject Ubl(Document d)
    {
        var issued = Clock.ToUtc(d.IssuedAt);
        var invoice = new JsonObject
        {
            ["ID"] = V(d.Number),
            ["IssueDate"] = V(issued.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ["IssueTime"] = V(issued.ToString("HH:mm:ss'Z'", CultureInfo.InvariantCulture)),
            ["InvoiceTypeCode"] = V(d.Type, ("listVersionID", "1.0")),
        };
        if (d.OriginalUuid is not null)
            invoice["BillingReference"] = One(new JsonObject { ["InvoiceDocumentReference"] = One(new JsonObject { ["ID"] = V(d.OriginalNumber), ["UUID"] = V(d.OriginalUuid) }) });
        invoice["DocumentCurrencyCode"] = V(d.Currency);
        invoice["TaxCurrencyCode"] = V(d.Currency);

        var supplier = PartyNode(d.Supplier);
        if (d.Supplier.MsicCode is { Length: > 0 } msic)
            supplier["IndustryClassificationCode"] = d.Supplier.MsicDescription is { } desc ? V(msic, ("name", desc)) : V(msic);
        invoice["AccountingSupplierParty"] = One(new JsonObject { ["Party"] = One(supplier) });
        invoice["AccountingCustomerParty"] = One(new JsonObject { ["Party"] = One(PartyNode(d.Buyer)) });
        if (Clean(d.PaymentMode) is { } mode) invoice["PaymentMeans"] = One(new JsonObject { ["PaymentMeansCode"] = V(mode) });

        invoice["TaxTotal"] = TaxTotal(d.Taxes, d.Currency);
        invoice["LegalMonetaryTotal"] = One(new JsonObject
        {
            ["TaxExclusiveAmount"] = Amount(d.Subtotal, d.Currency),
            ["TaxInclusiveAmount"] = Amount(d.GrandTotal, d.Currency),
            ["PayableAmount"] = Amount(d.GrandTotal, d.Currency),
        });
        invoice["InvoiceLine"] = new JsonArray([.. d.Lines.Select((line, i) => (JsonNode)LineNode(line, i, d.Currency, d.Consolidated))]);

        return new JsonObject
        {
            ["_D"] = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2",
            ["_A"] = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2",
            ["_B"] = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2",
            ["Invoice"] = One(invoice),
        };
    }

    static JsonObject LineNode(LineItem line, int i, string currency, bool consolidated)
    {
        // Consolidated e-invoices carry a single classification, 004 (LHDN rule).
        var codes = consolidated ? [Builder.ClassConsolidated] : line.ClassificationCodes;
        return new JsonObject
        {
            ["ID"] = V((i + 1).ToString("000", CultureInfo.InvariantCulture)),
            ["InvoicedQuantity"] = line.Unit is { } unit ? V(line.Quantity, ("unitCode", unit)) : V(line.Quantity),
            ["Item"] = One(new JsonObject
            {
                ["Description"] = V(Clean(line.Description)),
                ["CommodityClassification"] = new JsonArray([.. codes.Select(code => (JsonNode)new JsonObject { ["ItemClassificationCode"] = V(code, ("listID", "CLASS")) })]),
            }),
            ["Price"] = One(new JsonObject { ["PriceAmount"] = Amount(line.UnitPrice, currency) }),
            ["TaxTotal"] = TaxTotal(line.Taxes, currency),
            ["ItemPriceExtension"] = One(new JsonObject { ["Amount"] = Amount(line.Subtotal, currency) }),
            ["LineExtensionAmount"] = Amount(line.Subtotal - line.Discount, currency),
            ["AllowanceCharge"] = One(new JsonObject { ["ChargeIndicator"] = V(false), ["Amount"] = Amount(line.Discount, currency) }),
        };
    }

    static JsonArray TaxTotal(IReadOnlyList<Tax> taxes, string currency)
    {
        if (taxes.Count == 0) taxes = [new Tax("06", 0, 0)];
        return One(new JsonObject
        {
            ["TaxAmount"] = Amount(taxes.Sum(t => t.Amount), currency),
            ["TaxSubtotal"] = new JsonArray([.. taxes.Select(t =>
            {
                var subtotal = new JsonObject
                {
                    ["TaxCategory"] = One(new JsonObject
                    {
                        ["ID"] = V(t.Code),
                        ["TaxScheme"] = One(new JsonObject { ["ID"] = V("OTH", ("schemeID", "UN/ECE 5153"), ("schemeAgencyID", "6")) }),
                    }),
                    ["TaxableAmount"] = Amount(t.TaxableAmount, currency),
                    ["TaxAmount"] = Amount(t.Amount, currency),
                };
                if (t.Rate is { } rate and not 0) subtotal["Percent"] = V(rate);
                return (JsonNode)subtotal;
            })]),
        });
    }

    static JsonObject PartyNode(Party p)
    {
        var (idScheme, idValue) = Clean(p.Nric) is { } nric ? ("NRIC", nric) : ("BRN", Clean(p.Brn));
        var ids = new (string Scheme, string? Value)[] { ("TIN", Clean(p.Tin)), (idScheme, idValue), ("SST", Clean(p.SstNumber)), ("TTX", null) };
        var node = new JsonObject
        {
            ["PartyLegalEntity"] = One(new JsonObject { ["RegistrationName"] = V(Clean(p.Name)) }),
            ["PartyIdentification"] = new JsonArray([.. ids.Select(id => (JsonNode)new JsonObject { ["ID"] = V(id.Value ?? "NA", ("schemeID", id.Scheme)) })]),
        };

        var address = new JsonObject
        {
            ["AddressLine"] = One(new JsonObject { ["Line"] = V(Clean(p.AddressLine1) ?? "NA") }),
        };
        if (Clean(p.City) is { } city) address["CityName"] = V(city);
        if (Clean(p.Postcode) is { } postcode) address["PostalZone"] = V(postcode);
        address["CountrySubentityCode"] = V(Clean(p.State) ?? "17"); // 17 = Not Applicable
        address["Country"] = One(new JsonObject { ["IdentificationCode"] = V(p.Country, ("listID", "ISO3166-1"), ("listAgencyID", "6")) });
        node["PostalAddress"] = One(address);

        var digits = p.Phone is null ? "" : PhoneJunk().Replace(p.Phone, "");
        var contact = new JsonObject { ["Telephone"] = V(digits == "" ? "NA" : digits.StartsWith('+') ? digits : "+" + digits) };
        if (Clean(p.Email) is { } email) contact["ElectronicMail"] = V(email);
        node["Contact"] = One(contact);
        return node;
    }

    /// The UBL builder's `sanitize`: no control or zero-width characters, single spaces, trimmed; blank is null.
    static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var cleaned = Spaces().Replace(Invisible().Replace(text, ""), " ").Trim();
        return cleaned == "" ? null : cleaned;
    }

    [GeneratedRegex(@"[​-‍﻿\x00-\x1F\x7F]")]
    private static partial Regex Invisible();

    [GeneratedRegex(@"[\s\p{Z}]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[^0-9.]+")]
    private static partial Regex PhoneJunk();
}
