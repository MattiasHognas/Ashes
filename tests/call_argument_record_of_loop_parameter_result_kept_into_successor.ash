// A record built around a loop parameter as a call's argument whose result (a fresh string built
// from the parameter's parts) is consed into the next iteration's accumulator; the parameter is
// replaced by a registry holding the old one's names. Everything is read after 1,000 further
// allocations.
// expect: 4 r2!|r1!|a1! r3:r2:r1:a1
type Registry =
    | names: List(Str)

type Context =
    | registry: Registry
    | depth: Int

let labelOf (context: Context) (n: Int) =
    match context.registry with
        | Registry { names = names } ->
            match names with
                | [] -> "none"
                | first :: _ -> first + "!"

let recursive drive (registry: Registry) (i: Int) (acc: List(Str)) =
    if i == 0
    then (registry, acc)
    else
        let label = labelOf(Context(registry = registry, depth = i))(i)
        in drive(Registry(names = "r" + Ashes.Text.fromInt(4 - i) :: registry.names))(i - 1)(label :: acc)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("z" + Ashes.Text.fromInt(n) :: acc)

let run (n: Int) =
    match drive(Registry(names = ["a" + Ashes.Text.fromInt(n)]))(3)([]) with
        | (registry, labels) ->
            let _churned = churn(1000)([])
            in
                Ashes.Text.fromInt(Ashes.Collection.List.length(registry.names)) + " " + Ashes.Text.join("|")(labels) + " " + Ashes.Text.join(":")(registry.names)

1
|> run
|> Ashes.IO.print
