// A record bound by let in the exit arm of a loop stores the loop parameter and is read by a call.
// expect: 1001 1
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
    then
        let context = Context(registry = registry, depth = 0)
        in acc + reachOf(context)(i)
    else drive(registry)(i - 1)(acc + 1)

let registry = Registry(names = ["a" + Ashes.Text.fromInt(1)])

let total = drive(registry)(1000)(0)

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(registry.names)))
