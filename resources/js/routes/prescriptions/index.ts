import { queryParams, type RouteQueryOptions, type RouteDefinition, type RouteFormDefinition } from './../../wayfinder'
/**
* @see \App\Http\Controllers\Pharmacy\PrescriptionController::index
* @see app/Http/Controllers/Pharmacy/PrescriptionController.php:15
* @route '/prescriptions'
*/
export const index = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

index.definition = {
    methods: ["get","head"],
    url: '/prescriptions',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\PrescriptionController::index
* @see app/Http/Controllers/Pharmacy/PrescriptionController.php:15
* @route '/prescriptions'
*/
index.url = (options?: RouteQueryOptions) => {
    return index.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\PrescriptionController::index
* @see app/Http/Controllers/Pharmacy/PrescriptionController.php:15
* @route '/prescriptions'
*/
index.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\PrescriptionController::index
* @see app/Http/Controllers/Pharmacy/PrescriptionController.php:15
* @route '/prescriptions'
*/
index.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: index.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\PrescriptionController::index
* @see app/Http/Controllers/Pharmacy/PrescriptionController.php:15
* @route '/prescriptions'
*/
const indexForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\PrescriptionController::index
* @see app/Http/Controllers/Pharmacy/PrescriptionController.php:15
* @route '/prescriptions'
*/
indexForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\PrescriptionController::index
* @see app/Http/Controllers/Pharmacy/PrescriptionController.php:15
* @route '/prescriptions'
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

const prescriptions = {
    index: Object.assign(index, index),
}

export default prescriptions