import { queryParams, type RouteQueryOptions, type RouteDefinition, type RouteFormDefinition, applyUrlDefaults } from './../../../../../wayfinder'
/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::submitSale
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:63
* @route '/einvoice/sales/{sale}'
*/
export const submitSale = (args: { sale: number | { id: number } } | [sale: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: submitSale.url(args, options),
    method: 'post',
})

submitSale.definition = {
    methods: ["post"],
    url: '/einvoice/sales/{sale}',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::submitSale
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:63
* @route '/einvoice/sales/{sale}'
*/
submitSale.url = (args: { sale: number | { id: number } } | [sale: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions) => {
    if (typeof args === 'string' || typeof args === 'number') {
        args = { sale: args }
    }

    if (typeof args === 'object' && !Array.isArray(args) && 'id' in args) {
        args = { sale: args.id }
    }

    if (Array.isArray(args)) {
        args = {
            sale: args[0],
        }
    }

    args = applyUrlDefaults(args)

    const parsedArgs = {
        sale: typeof args.sale === 'object'
        ? args.sale.id
        : args.sale,
    }

    return submitSale.definition.url
            .replace('{sale}', parsedArgs.sale.toString())
            .replace(/\/+$/, '') + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::submitSale
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:63
* @route '/einvoice/sales/{sale}'
*/
submitSale.post = (args: { sale: number | { id: number } } | [sale: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: submitSale.url(args, options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::submitSale
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:63
* @route '/einvoice/sales/{sale}'
*/
const submitSaleForm = (args: { sale: number | { id: number } } | [sale: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: submitSale.url(args, options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::submitSale
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:63
* @route '/einvoice/sales/{sale}'
*/
submitSaleForm.post = (args: { sale: number | { id: number } } | [sale: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: submitSale.url(args, options),
    method: 'post',
})

submitSale.form = submitSaleForm

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::submitRefund
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:70
* @route '/einvoice/refunds/{refund}'
*/
export const submitRefund = (args: { refund: number | { id: number } } | [refund: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: submitRefund.url(args, options),
    method: 'post',
})

submitRefund.definition = {
    methods: ["post"],
    url: '/einvoice/refunds/{refund}',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::submitRefund
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:70
* @route '/einvoice/refunds/{refund}'
*/
submitRefund.url = (args: { refund: number | { id: number } } | [refund: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions) => {
    if (typeof args === 'string' || typeof args === 'number') {
        args = { refund: args }
    }

    if (typeof args === 'object' && !Array.isArray(args) && 'id' in args) {
        args = { refund: args.id }
    }

    if (Array.isArray(args)) {
        args = {
            refund: args[0],
        }
    }

    args = applyUrlDefaults(args)

    const parsedArgs = {
        refund: typeof args.refund === 'object'
        ? args.refund.id
        : args.refund,
    }

    return submitRefund.definition.url
            .replace('{refund}', parsedArgs.refund.toString())
            .replace(/\/+$/, '') + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::submitRefund
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:70
* @route '/einvoice/refunds/{refund}'
*/
submitRefund.post = (args: { refund: number | { id: number } } | [refund: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: submitRefund.url(args, options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::submitRefund
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:70
* @route '/einvoice/refunds/{refund}'
*/
const submitRefundForm = (args: { refund: number | { id: number } } | [refund: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: submitRefund.url(args, options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::submitRefund
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:70
* @route '/einvoice/refunds/{refund}'
*/
submitRefundForm.post = (args: { refund: number | { id: number } } | [refund: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: submitRefund.url(args, options),
    method: 'post',
})

submitRefund.form = submitRefundForm

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::poll
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:94
* @route '/einvoice/{einvoice}/poll'
*/
export const poll = (args: { einvoice: number | { id: number } } | [einvoice: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: poll.url(args, options),
    method: 'post',
})

poll.definition = {
    methods: ["post"],
    url: '/einvoice/{einvoice}/poll',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::poll
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:94
* @route '/einvoice/{einvoice}/poll'
*/
poll.url = (args: { einvoice: number | { id: number } } | [einvoice: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions) => {
    if (typeof args === 'string' || typeof args === 'number') {
        args = { einvoice: args }
    }

    if (typeof args === 'object' && !Array.isArray(args) && 'id' in args) {
        args = { einvoice: args.id }
    }

    if (Array.isArray(args)) {
        args = {
            einvoice: args[0],
        }
    }

    args = applyUrlDefaults(args)

    const parsedArgs = {
        einvoice: typeof args.einvoice === 'object'
        ? args.einvoice.id
        : args.einvoice,
    }

    return poll.definition.url
            .replace('{einvoice}', parsedArgs.einvoice.toString())
            .replace(/\/+$/, '') + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::poll
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:94
* @route '/einvoice/{einvoice}/poll'
*/
poll.post = (args: { einvoice: number | { id: number } } | [einvoice: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: poll.url(args, options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::poll
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:94
* @route '/einvoice/{einvoice}/poll'
*/
const pollForm = (args: { einvoice: number | { id: number } } | [einvoice: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: poll.url(args, options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::poll
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:94
* @route '/einvoice/{einvoice}/poll'
*/
pollForm.post = (args: { einvoice: number | { id: number } } | [einvoice: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: poll.url(args, options),
    method: 'post',
})

poll.form = pollForm

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::index
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:36
* @route '/einvoice'
*/
export const index = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

index.definition = {
    methods: ["get","head"],
    url: '/einvoice',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::index
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:36
* @route '/einvoice'
*/
index.url = (options?: RouteQueryOptions) => {
    return index.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::index
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:36
* @route '/einvoice'
*/
index.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::index
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:36
* @route '/einvoice'
*/
index.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: index.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::index
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:36
* @route '/einvoice'
*/
const indexForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::index
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:36
* @route '/einvoice'
*/
indexForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::index
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:36
* @route '/einvoice'
*/
indexForm.head = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url({
        [options?.mergeQuery ? 'mergeQuery' : 'query']: {
            _method: 'HEAD',
            ...(options?.query ?? options?.mergeQuery ?? {}),
        }
    }),
    method: 'get',
})

index.form = indexForm

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::consolidate
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:77
* @route '/einvoice/consolidate'
*/
export const consolidate = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: consolidate.url(options),
    method: 'post',
})

consolidate.definition = {
    methods: ["post"],
    url: '/einvoice/consolidate',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::consolidate
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:77
* @route '/einvoice/consolidate'
*/
consolidate.url = (options?: RouteQueryOptions) => {
    return consolidate.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::consolidate
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:77
* @route '/einvoice/consolidate'
*/
consolidate.post = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: consolidate.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::consolidate
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:77
* @route '/einvoice/consolidate'
*/
const consolidateForm = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: consolidate.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::consolidate
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:77
* @route '/einvoice/consolidate'
*/
consolidateForm.post = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: consolidate.url(options),
    method: 'post',
})

consolidate.form = consolidateForm

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::saveSettings
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:122
* @route '/einvoice/settings'
*/
export const saveSettings = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: saveSettings.url(options),
    method: 'post',
})

saveSettings.definition = {
    methods: ["post"],
    url: '/einvoice/settings',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::saveSettings
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:122
* @route '/einvoice/settings'
*/
saveSettings.url = (options?: RouteQueryOptions) => {
    return saveSettings.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::saveSettings
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:122
* @route '/einvoice/settings'
*/
saveSettings.post = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: saveSettings.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::saveSettings
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:122
* @route '/einvoice/settings'
*/
const saveSettingsForm = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: saveSettings.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::saveSettings
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:122
* @route '/einvoice/settings'
*/
saveSettingsForm.post = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: saveSettings.url(options),
    method: 'post',
})

saveSettings.form = saveSettingsForm

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::cancel
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:107
* @route '/einvoice/{einvoice}/cancel'
*/
export const cancel = (args: { einvoice: number | { id: number } } | [einvoice: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: cancel.url(args, options),
    method: 'post',
})

cancel.definition = {
    methods: ["post"],
    url: '/einvoice/{einvoice}/cancel',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::cancel
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:107
* @route '/einvoice/{einvoice}/cancel'
*/
cancel.url = (args: { einvoice: number | { id: number } } | [einvoice: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions) => {
    if (typeof args === 'string' || typeof args === 'number') {
        args = { einvoice: args }
    }

    if (typeof args === 'object' && !Array.isArray(args) && 'id' in args) {
        args = { einvoice: args.id }
    }

    if (Array.isArray(args)) {
        args = {
            einvoice: args[0],
        }
    }

    args = applyUrlDefaults(args)

    const parsedArgs = {
        einvoice: typeof args.einvoice === 'object'
        ? args.einvoice.id
        : args.einvoice,
    }

    return cancel.definition.url
            .replace('{einvoice}', parsedArgs.einvoice.toString())
            .replace(/\/+$/, '') + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::cancel
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:107
* @route '/einvoice/{einvoice}/cancel'
*/
cancel.post = (args: { einvoice: number | { id: number } } | [einvoice: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: cancel.url(args, options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::cancel
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:107
* @route '/einvoice/{einvoice}/cancel'
*/
const cancelForm = (args: { einvoice: number | { id: number } } | [einvoice: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: cancel.url(args, options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\EInvoiceController::cancel
* @see app/Http/Controllers/Pharmacy/EInvoiceController.php:107
* @route '/einvoice/{einvoice}/cancel'
*/
cancelForm.post = (args: { einvoice: number | { id: number } } | [einvoice: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: cancel.url(args, options),
    method: 'post',
})

cancel.form = cancelForm

const EInvoiceController = { submitSale, submitRefund, poll, index, consolidate, saveSettings, cancel }

export default EInvoiceController