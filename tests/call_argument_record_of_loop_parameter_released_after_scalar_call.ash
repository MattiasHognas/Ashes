// A record built around a loop parameter as a call's argument, inside a let value, where the call's
// scalar result cannot hold it: the reference the record took is released after the call, and the
// parameter is read again after the loop and 1,000 further allocations.
// expect: 503500 a1:b1
type Registry =
    | names: List(Str)

type Context =
    | registry: Registry
    | depth: Int

let reachOf (context: Context) (n: Int) =
    match context.registry with
        | Registry { names = names } -> Ashes.Collection.List.length(names) + n + context.depth

let recursive drive (registry: Registry) (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let k = reachOf(Context(registry = registry, depth = 1))(i)
        in drive(registry)(i - 1)(acc + k)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("z" + Ashes.Text.fromInt(n) :: acc)

let run (n: Int) =
    (let registry = Registry(names = ["a" + Ashes.Text.fromInt(n), "b" + Ashes.Text.fromInt(n)])
    in
        let total = drive(registry)(1000)(0)
        in
            let _churned = churn(1000)([])
            in Ashes.Text.fromInt(total) + " " + Ashes.Text.join(":")(registry.names))

1
|> run
|> Ashes.IO.print
