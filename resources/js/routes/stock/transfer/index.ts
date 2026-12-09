import { queryParams, type RouteQueryOptions, type RouteDefinition, type RouteFormDefinition } from './../../../wayfinder'
/**
* @see \App\Http\Controllers\Pharmacy\StockController::store
* @see app/Http/Controllers/Pharmacy/StockController.php:121
* @route '/stock/transfer'
*/
export const store = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: store.url(options),
    method: 'post',
})

store.definition = {
    methods: ["post"],
    url: '/stock/transfer',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\StockController::store
* @see app/Http/Controllers/Pharmacy/StockController.php:121
* @route '/stock/transfer'
*/
store.url = (options?: RouteQueryOptions) => {
    return store.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\StockController::store
* @see app/Http/Controllers/Pharmacy/StockController.php:121
* @route '/stock/transfer'
*/
store.post = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: store.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::store
* @see app/Http/Controllers/Pharmacy/StockController.php:121
* @route '/stock/transfer'
*/
const storeForm = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: store.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::store
* @see app/Http/Controllers/Pharmacy/StockController.php:121
* @route '/stock/transfer'
*/
storeForm.post = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: store.url(options),
    method: 'post',
})

store.form = storeForm

const transfer = {
    store: Object.assign(store, store),
}

export default transfer