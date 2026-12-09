import { queryParams, type RouteQueryOptions, type RouteDefinition, type RouteFormDefinition } from './../../wayfinder'
/**
* @see \App\Http\Controllers\Pharmacy\RegisterController::index
* @see app/Http/Controllers/Pharmacy/RegisterController.php:15
* @route '/register'
*/
export const index = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

index.definition = {
    methods: ["get","head"],
    url: '/register',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\RegisterController::index
* @see app/Http/Controllers/Pharmacy/RegisterController.php:15
* @route '/register'
*/
index.url = (options?: RouteQueryOptions) => {
    return index.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\RegisterController::index
* @see app/Http/Controllers/Pharmacy/RegisterController.php:15
* @route '/register'
*/
index.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\RegisterController::index
* @see app/Http/Controllers/Pharmacy/RegisterController.php:15
* @route '/register'
*/
index.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: index.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\RegisterController::index
* @see app/Http/Controllers/Pharmacy/RegisterController.php:15
* @route '/register'
*/
const indexForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\RegisterController::index
* @see app/Http/Controllers/Pharmacy/RegisterController.php:15
* @route '/register'
*/
indexForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\RegisterController::index
* @see app/Http/Controllers/Pharmacy/RegisterController.php:15
* @route '/register'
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

const register = {
    index: Object.assign(index, index),
}

export default register