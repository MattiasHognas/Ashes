// A record bound by let in a loop body stores the unchanged loop parameter and is passed to one
// call; the caller reads the parameter after the loop.
// expect: 501500 1
type Registry =
    | names: List(Str)

type Context =
    | registry: Registry
    | depth: Int

let reachOf (context: Context) (n: Int) =
    match context.registry with
        | Registry { names = names } -> Ashes.Collection.List.length(names) + n

let recursive drive (registry: Registry) (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let context = Context(registry = registry, depth = 0)
        in
            let k = reachOf(context)(i)
            in drive(registry)(i - 1)(acc + k)

let registry = Registry(names = ["a" + Ashes.Text.fromInt(1)])

let total = drive(registry)(1000)(0)

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(registry.names)))
