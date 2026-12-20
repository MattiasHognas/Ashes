// A record bound by let in a loop body stores the loop parameter, is read by one call and is then
// dead; the parameter is replaced by a fresh value every iteration and an earlier one is read at the
// end, after 1,000 further allocations.
// expect: r2 1000
type Registry =
    | names: List(Str)

type Context =
    | registry: Registry
    | depth: Int

type Wrap =
    | inner: Context
    | tag: Str

let nameOf (context: Context) =
    match context.registry with
        | Registry { names = names } ->
            match names with
                | [] -> "none"
                | first :: _ -> first

let keep (context: Context) (i: Int) = Wrap(inner = context, tag = "t" + Ashes.Text.fromInt(i))

let fresh (i: Int) = Registry(names = ["r" + Ashes.Text.fromInt(i), "s" + Ashes.Text.fromInt(i)])

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive drive (registry: Registry) (keepIt: Registry) (i: Int) (acc: Int) =
    if i == 0
    then nameOf(Context(registry = keepIt, depth = acc))
    else
        let context = Context(registry = registry, depth = i)
        in
            drive(fresh(i))(registry)(i - 1)(acc + Ashes.Text.byteLength(nameOf(context)))

let s =
    drive(fresh(5000))(fresh(1))(1000)(0)

let junk = build(1000)([])

Ashes.IO.print(s + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
