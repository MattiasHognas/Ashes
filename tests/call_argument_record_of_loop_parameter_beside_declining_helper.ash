// A record built around a loop parameter as a scalar call's argument, while a closure capturing the
// same parameter is carried to the next iteration, beside an unused declining helper; the last closure runs after the loop and
// 1,000 further allocations.
// expect: 500500 2:p1
type Registry =
    | names: List(Str)

type Context =
    | registry: Registry
    | depth: Int

let thunk f x =
    given (_u) -> f(x)

let reachOf (context: Context) (n: Int) =
    match context.registry with
        | Registry { names = names } -> Ashes.Collection.List.length(names) * n + context.depth

let recursive drive (registry: Registry) (i: Int) (acc: Int) (reader: Int -> Str) =
    if i == 0
    then (acc, reader)
    else
        let k = reachOf(Context(registry = registry, depth = 0))(i)
        in
            drive(registry)(i - 1)(acc + k)(given (u) -> Ashes.Text.fromInt(u) + ":" + Ashes.Text.join(",")(registry.names))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("z" + Ashes.Text.fromInt(n) :: acc)

let run (n: Int) =
    match drive(Registry(names = ["p" + Ashes.Text.fromInt(n)]))(1000)(0)(given (u) -> "none") with
        | (total, reader) ->
            let _churned = churn(1000)([])
            in Ashes.Text.fromInt(total) + " " + reader(2)

1
|> run
|> Ashes.IO.print
