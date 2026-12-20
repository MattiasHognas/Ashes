// A let-bound record holding the loop parameter is kept by a callee whose result the loop returns;
// it is read after 1,000 further allocations.
// expect: r1 t0 1000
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

let recursive drive (registry: Registry) (i: Int) =
    if i == 0
    then
        let w =
            let context = Context(registry = registry, depth = i)
            in keep(context)(i)
        in w
    else
        drive(fresh(i))(i - 1)

let w =
    drive(fresh(5000))(1000)

let junk = build(1000)([])

Ashes.IO.print(nameOf(w.inner) + " " + w.tag + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
