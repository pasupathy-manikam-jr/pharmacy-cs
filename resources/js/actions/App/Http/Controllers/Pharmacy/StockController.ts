import { queryParams, type RouteQueryOptions, type RouteDefinition, type RouteFormDefinition, applyUrlDefaults } from './../../../../../wayfinder'
/**
* @see \App\Http\Controllers\Pharmacy\StockController::index
* @see app/Http/Controllers/Pharmacy/StockController.php:23
* @route '/stock'
*/
export const index = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

index.definition = {
    methods: ["get","head"],
    url: '/stock',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\StockController::index
* @see app/Http/Controllers/Pharmacy/StockController.php:23
* @route '/stock'
*/
index.url = (options?: RouteQueryOptions) => {
    return index.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\StockController::index
* @see app/Http/Controllers/Pharmacy/StockController.php:23
* @route '/stock'
*/
index.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::index
* @see app/Http/Controllers/Pharmacy/StockController.php:23
* @route '/stock'
*/
index.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: index.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::index
* @see app/Http/Controllers/Pharmacy/StockController.php:23
* @route '/stock'
*/
const indexForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::index
* @see app/Http/Controllers/Pharmacy/StockController.php:23
* @route '/stock'
*/
indexForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: index.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::index
* @see app/Http/Controllers/Pharmacy/StockController.php:23
* @route '/stock'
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
* @see \App\Http\Controllers\Pharmacy\StockController::movements
* @see app/Http/Controllers/Pharmacy/StockController.php:80
* @route '/stock/movements'
*/
export const movements = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: movements.url(options),
    method: 'get',
})

movements.definition = {
    methods: ["get","head"],
    url: '/stock/movements',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\StockController::movements
* @see app/Http/Controllers/Pharmacy/StockController.php:80
* @route '/stock/movements'
*/
movements.url = (options?: RouteQueryOptions) => {
    return movements.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\StockController::movements
* @see app/Http/Controllers/Pharmacy/StockController.php:80
* @route '/stock/movements'
*/
movements.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: movements.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::movements
* @see app/Http/Controllers/Pharmacy/StockController.php:80
* @route '/stock/movements'
*/
movements.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: movements.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::movements
* @see app/Http/Controllers/Pharmacy/StockController.php:80
* @route '/stock/movements'
*/
const movementsForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: movements.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::movements
* @see app/Http/Controllers/Pharmacy/StockController.php:80
* @route '/stock/movements'
*/
movementsForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: movements.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::movements
* @see app/Http/Controllers/Pharmacy/StockController.php:80
* @route '/stock/movements'
*/
movementsForm.head = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: movements.url({
        [options?.mergeQuery ? 'mergeQuery' : 'query']: {
            _method: 'HEAD',
            ...(options?.query ?? options?.mergeQuery ?? {}),
        }
    }),
    method: 'get',
})

movements.form = movementsForm

/**
* @see \App\Http\Controllers\Pharmacy\StockController::adjust
* @see app/Http/Controllers/Pharmacy/StockController.php:59
* @route '/stock/{batch}/adjust'
*/
export const adjust = (args: { batch: number | { id: number } } | [batch: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: adjust.url(args, options),
    method: 'post',
})

adjust.definition = {
    methods: ["post"],
    url: '/stock/{batch}/adjust',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\StockController::adjust
* @see app/Http/Controllers/Pharmacy/StockController.php:59
* @route '/stock/{batch}/adjust'
*/
adjust.url = (args: { batch: number | { id: number } } | [batch: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions) => {
    if (typeof args === 'string' || typeof args === 'number') {
        args = { batch: args }
    }

    if (typeof args === 'object' && !Array.isArray(args) && 'id' in args) {
        args = { batch: args.id }
    }

    if (Array.isArray(args)) {
        args = {
            batch: args[0],
        }
    }

    args = applyUrlDefaults(args)

    const parsedArgs = {
        batch: typeof args.batch === 'object'
        ? args.batch.id
        : args.batch,
    }

    return adjust.definition.url
            .replace('{batch}', parsedArgs.batch.toString())
            .replace(/\/+$/, '') + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\StockController::adjust
* @see app/Http/Controllers/Pharmacy/StockController.php:59
* @route '/stock/{batch}/adjust'
*/
adjust.post = (args: { batch: number | { id: number } } | [batch: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: adjust.url(args, options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::adjust
* @see app/Http/Controllers/Pharmacy/StockController.php:59
* @route '/stock/{batch}/adjust'
*/
const adjustForm = (args: { batch: number | { id: number } } | [batch: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: adjust.url(args, options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::adjust
* @see app/Http/Controllers/Pharmacy/StockController.php:59
* @route '/stock/{batch}/adjust'
*/
adjustForm.post = (args: { batch: number | { id: number } } | [batch: number | { id: number } ] | number | { id: number }, options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: adjust.url(args, options),
    method: 'post',
})

adjust.form = adjustForm

/**
* @see \App\Http\Controllers\Pharmacy\StockController::transfer
* @see app/Http/Controllers/Pharmacy/StockController.php:101
* @route '/stock/transfer'
*/
export const transfer = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: transfer.url(options),
    method: 'get',
})

transfer.definition = {
    methods: ["get","head"],
    url: '/stock/transfer',
} satisfies RouteDefinition<["get","head"]>

/**
* @see \App\Http\Controllers\Pharmacy\StockController::transfer
* @see app/Http/Controllers/Pharmacy/StockController.php:101
* @route '/stock/transfer'
*/
transfer.url = (options?: RouteQueryOptions) => {
    return transfer.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\StockController::transfer
* @see app/Http/Controllers/Pharmacy/StockController.php:101
* @route '/stock/transfer'
*/
transfer.get = (options?: RouteQueryOptions): RouteDefinition<'get'> => ({
    url: transfer.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::transfer
* @see app/Http/Controllers/Pharmacy/StockController.php:101
* @route '/stock/transfer'
*/
transfer.head = (options?: RouteQueryOptions): RouteDefinition<'head'> => ({
    url: transfer.url(options),
    method: 'head',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::transfer
* @see app/Http/Controllers/Pharmacy/StockController.php:101
* @route '/stock/transfer'
*/
const transferForm = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: transfer.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::transfer
* @see app/Http/Controllers/Pharmacy/StockController.php:101
* @route '/stock/transfer'
*/
transferForm.get = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: transfer.url(options),
    method: 'get',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::transfer
* @see app/Http/Controllers/Pharmacy/StockController.php:101
* @route '/stock/transfer'
*/
transferForm.head = (options?: RouteQueryOptions): RouteFormDefinition<'get'> => ({
    action: transfer.url({
        [options?.mergeQuery ? 'mergeQuery' : 'query']: {
            _method: 'HEAD',
            ...(options?.query ?? options?.mergeQuery ?? {}),
        }
    }),
    method: 'get',
})

transfer.form = transferForm

/**
* @see \App\Http\Controllers\Pharmacy\StockController::storeTransfer
* @see app/Http/Controllers/Pharmacy/StockController.php:121
* @route '/stock/transfer'
*/
export const storeTransfer = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: storeTransfer.url(options),
    method: 'post',
})

storeTransfer.definition = {
    methods: ["post"],
    url: '/stock/transfer',
} satisfies RouteDefinition<["post"]>

/**
* @see \App\Http\Controllers\Pharmacy\StockController::storeTransfer
* @see app/Http/Controllers/Pharmacy/StockController.php:121
* @route '/stock/transfer'
*/
storeTransfer.url = (options?: RouteQueryOptions) => {
    return storeTransfer.definition.url + queryParams(options)
}

/**
* @see \App\Http\Controllers\Pharmacy\StockController::storeTransfer
* @see app/Http/Controllers/Pharmacy/StockController.php:121
* @route '/stock/transfer'
*/
storeTransfer.post = (options?: RouteQueryOptions): RouteDefinition<'post'> => ({
    url: storeTransfer.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::storeTransfer
* @see app/Http/Controllers/Pharmacy/StockController.php:121
* @route '/stock/transfer'
*/
const storeTransferForm = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: storeTransfer.url(options),
    method: 'post',
})

/**
* @see \App\Http\Controllers\Pharmacy\StockController::storeTransfer
* @see app/Http/Controllers/Pharmacy/StockController.php:121
* @route '/stock/transfer'
*/
storeTransferForm.post = (options?: RouteQueryOptions): RouteFormDefinition<'post'> => ({
    action: storeTransfer.url(options),
    method: 'post',
})

storeTransfer.form = storeTransferForm

const StockController = { index, movements, adjust, transfer, storeTransfer }

export default StockController