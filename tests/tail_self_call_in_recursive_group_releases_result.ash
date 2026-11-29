// expect: 210
// A function in a recursive group calling itself in tail position reads the callee's returns bit:
// the list it gets back is taken over when reference-counted and copied out of the arena otherwise,
// so no level's result stays behind.
type E =
    | EVar(Str)
    | ELet(Str, E, E)
    | EList(List(E))

let recursive collectFree expression bound free =
    match expression with
        | EVar(name) -> name :: free
        | ELet(name, value, body) ->
            let valueFree = collectFree(value)(bound)(free)
            in collectFree(body)(bound)(valueFree)
        | EList(items) -> collectAll(items)(bound)(free)
and collectAll items bound free =
    match items with
        | [] -> free
        | item :: rest ->
            free
            |> collectFree(item)(bound)
            |> collectAll(rest)(bound)

let recursive build (n: Int) =
    if n == 0
    then EVar("x")
    else
        n - 1
        |> build
        |> ELet("v")(EVar("w"))

let recursive rounds (k: Int) (total: Int) =
    if k == 0
    then total
    else
        rounds(k - 1)(total + Ashes.Collection.List.length(collectFree(build(20))([])([])))

0
|> rounds(10)
|> Ashes.IO.print
