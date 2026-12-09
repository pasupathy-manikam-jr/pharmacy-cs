import { queryParams, type RouteQueryOptions, type RouteDefinition, type RouteFormDefinition } from './../../../../../wayfinder'
/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::create
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:27
* @route '/products/import'
*/
export const create = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: create.url(options),
    method: 'get',
})

create.definition = {
    methods: ["get","head"],
    url: '/products/import',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::create
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:27
* @route '/products/import'
*/
create.url = (options?: RouteQueryOptions) => {
    return create.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::create
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:27
* @route '/products/import'
*/
create.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: create.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::create
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:27
* @route '/products/import'
*/
create.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: create.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::create
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:27
* @route '/products/import'
*/
const createForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: create.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::create
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:27
* @route '/products/import'
*/
createForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: create.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::create
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:27
* @route '/products/import'
*/
createForm.head = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: create.url({
        [options?.mergeQuery ? 'mergeQuery' : 'query']: {
            _method: 'HEAD',
            ...(options?.query ?? options?.mergeQuery ?? {}),
        }
    }),
    method: 'get',
})

create.form = createForm

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::template
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:32
* @route '/products/import/template'
*/
export const template = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: template.url(options),
    method: 'get',
})

template.definition = {
    methods: ["get","head"],
    url: '/products/import/template',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::template
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:32
* @route '/products/import/template'
*/
template.url = (options?: RouteQueryOptions) => {
    return template.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::template
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:32
* @route '/products/import/template'
*/
template.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: template.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::template
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:32
* @route '/products/import/template'
*/
template.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: template.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::template
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:32
* @route '/products/import/template'
*/
const templateForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: template.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::template
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:32
* @route '/products/import/template'
*/
templateForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: template.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::template
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:32
* @route '/products/import/template'
*/
templateForm.head = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: template.url({
        [options?.mergeQuery ? 'mergeQuery' : 'query']: {
            _method: 'HEAD',
            ...(options?.query ?? options?.mergeQuery ?? {}),
        }
    }),
    method: 'get',
})

template.form = templateForm

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::store
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:45
* @route '/products/import'
*/
export const store = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: store.url(options),
    method: 'post',
})

store.definition = {
    methods: ["post"],
    url: '/products/import',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::store
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:45
* @route '/products/import'
*/
store.url = (options?: RouteQueryOptions) => {
    return store.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::store
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:45
* @route '/products/import'
*/
store.post = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: store.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::store
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:45
* @route '/products/import'
*/
const storeForm = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: store.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\ProductImportController::store
* @see app/Http/Controllers/Pharmacy/ProductImportController.php:45
* @route '/products/import'
*/
storeForm.post = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: store.url(options),
    method: 'post',
})

store.form = storeForm

const ProductImportController = { create, template, store }

export default ProductImportController