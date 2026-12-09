import { queryParams, type RouteQueryOptions, type RouteDefinition, type RouteFormDefinition } from './../../wayfinder'
/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::index
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:21
* @route '/receipts'
*/
export const index = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

index.definition = {
    methods: ["get","head"],
    url: '/receipts',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::index
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:21
* @route '/receipts'
*/
index.url = (options?: RouteQueryOptions) => {
    return index.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::index
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:21
* @route '/receipts'
*/
index.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::index
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:21
* @route '/receipts'
*/
index.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: index.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::index
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:21
* @route '/receipts'
*/
const indexForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::index
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:21
* @route '/receipts'
*/
indexForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::index
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:21
* @route '/receipts'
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
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::create
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:37
* @route '/receipts/create'
*/
export const create = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: create.url(options),
    method: 'get',
})

create.definition = {
    methods: ["get","head"],
    url: '/receipts/create',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::create
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:37
* @route '/receipts/create'
*/
create.url = (options?: RouteQueryOptions) => {
    return create.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::create
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:37
* @route '/receipts/create'
*/
create.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: create.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::create
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:37
* @route '/receipts/create'
*/
create.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: create.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::create
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:37
* @route '/receipts/create'
*/
const createForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: create.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::create
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:37
* @route '/receipts/create'
*/
createForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: create.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::create
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:37
* @route '/receipts/create'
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
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::store
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:55
* @route '/receipts'
*/
export const store = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: store.url(options),
    method: 'post',
})

store.definition = {
    methods: ["post"],
    url: '/receipts',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::store
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:55
* @route '/receipts'
*/
store.url = (options?: RouteQueryOptions) => {
    return store.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::store
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:55
* @route '/receipts'
*/
store.post = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: store.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::store
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:55
* @route '/receipts'
*/
const storeForm = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: store.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\GoodsReceiptController::store
* @see app/Http/Controllers/Pharmacy/GoodsReceiptController.php:55
* @route '/receipts'
*/
storeForm.post = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: store.url(options),
    method: 'post',
})

store.form = storeForm

const receipts = {
    index: Object.assign(index, index),
    create: Object.assign(create, create),
    store: Object.assign(store, store),
}

export default receipts