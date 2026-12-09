import { queryParams, type RouteQueryOptions, type RouteDefinition, type RouteFormDefinition } from './../../wayfinder'
/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::index
* @see app/Http/Controllers/Pharmacy/ShiftController.php:19
* @route '/shifts'
*/
export const index = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

index.definition = {
    methods: ["get","head"],
    url: '/shifts',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::index
* @see app/Http/Controllers/Pharmacy/ShiftController.php:19
* @route '/shifts'
*/
index.url = (options?: RouteQueryOptions) => {
    return index.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::index
* @see app/Http/Controllers/Pharmacy/ShiftController.php:19
* @route '/shifts'
*/
index.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::index
* @see app/Http/Controllers/Pharmacy/ShiftController.php:19
* @route '/shifts'
*/
index.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: index.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::index
* @see app/Http/Controllers/Pharmacy/ShiftController.php:19
* @route '/shifts'
*/
const indexForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::index
* @see app/Http/Controllers/Pharmacy/ShiftController.php:19
* @route '/shifts'
*/
indexForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::index
* @see app/Http/Controllers/Pharmacy/ShiftController.php:19
* @route '/shifts'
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
* @see \App\Http\Controllers\Pharmacy\ShiftController::store
* @see app/Http/Controllers/Pharmacy/ShiftController.php:40
* @route '/shifts'
*/
export const store = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: store.url(options),
    method: 'post',
})

store.definition = {
    methods: ["post"],
    url: '/shifts',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::store
* @see app/Http/Controllers/Pharmacy/ShiftController.php:40
* @route '/shifts'
*/
store.url = (options?: RouteQueryOptions) => {
    return store.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::store
* @see app/Http/Controllers/Pharmacy/ShiftController.php:40
* @route '/shifts'
*/
store.post = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: store.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::store
* @see app/Http/Controllers/Pharmacy/ShiftController.php:40
* @route '/shifts'
*/
const storeForm = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: store.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::store
* @see app/Http/Controllers/Pharmacy/ShiftController.php:40
* @route '/shifts'
*/
storeForm.post = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: store.url(options),
    method: 'post',
})

store.form = storeForm

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::close
* @see app/Http/Controllers/Pharmacy/ShiftController.php:57
* @route '/shifts/close'
*/
export const close = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: close.url(options),
    method: 'post',
})

close.definition = {
    methods: ["post"],
    url: '/shifts/close',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::close
* @see app/Http/Controllers/Pharmacy/ShiftController.php:57
* @route '/shifts/close'
*/
close.url = (options?: RouteQueryOptions) => {
    return close.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::close
* @see app/Http/Controllers/Pharmacy/ShiftController.php:57
* @route '/shifts/close'
*/
close.post = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: close.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::close
* @see app/Http/Controllers/Pharmacy/ShiftController.php:57
* @route '/shifts/close'
*/
const closeForm = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: close.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\ShiftController::close
* @see app/Http/Controllers/Pharmacy/ShiftController.php:57
* @route '/shifts/close'
*/
closeForm.post = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: close.url(options),
    method: 'post',
})

close.form = closeForm

const shifts = {
    index: Object.assign(index, index),
    store: Object.assign(store, store),
    close: Object.assign(close, close),
}

export default shifts