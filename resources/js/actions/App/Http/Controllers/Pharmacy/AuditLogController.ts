import { queryParams, type RouteQueryOptions, type RouteDefinition, type RouteFormDefinition } from './../../../../../wayfinder'
/**
* @see \App\Http\Controllers\Pharmacy\AuditLogController::__invoke
* @see app/Http/Controllers/Pharmacy/AuditLogController.php:15
* @route '/audit'
*/
const AuditLogController = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: AuditLogController.url(options),
    method: 'get',
})

AuditLogController.definition = {
    methods: ["get","head"],
    url: '/audit',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\AuditLogController::__invoke
* @see app/Http/Controllers/Pharmacy/AuditLogController.php:15
* @route '/audit'
*/
AuditLogController.url = (options?: RouteQueryOptions) => {
    return AuditLogController.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\AuditLogController::__invoke
* @see app/Http/Controllers/Pharmacy/AuditLogController.php:15
* @route '/audit'
*/
AuditLogController.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: AuditLogController.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\AuditLogController::__invoke
* @see app/Http/Controllers/Pharmacy/AuditLogController.php:15
* @route '/audit'
*/
AuditLogController.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: AuditLogController.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\AuditLogController::__invoke
* @see app/Http/Controllers/Pharmacy/AuditLogController.php:15
* @route '/audit'
*/
const AuditLogControllerForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: AuditLogController.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\AuditLogController::__invoke
* @see app/Http/Controllers/Pharmacy/AuditLogController.php:15
* @route '/audit'
*/
AuditLogControllerForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: AuditLogController.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\AuditLogController::__invoke
* @see app/Http/Controllers/Pharmacy/AuditLogController.php:15
* @route '/audit'
*/
AuditLogControllerForm.head = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: AuditLogController.url({
        [options?.mergeQuery ? 'mergeQuery' : 'query']: {
            _method: 'HEAD',
            ...(options?.query ?? options?.mergeQuery ?? {}),
        }
    }),
    method: 'get',
})

AuditLogController.form = AuditLogControllerForm

export default AuditLogController