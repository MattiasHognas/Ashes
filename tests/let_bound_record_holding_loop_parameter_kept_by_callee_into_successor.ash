// A let-bound record holding the loop parameter is kept by a callee whose result becomes the next
// iteration's state while the parameter is replaced; the state is read after 1,000 allocations.
// expect: r2 t1 1000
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

let recursive drive (registry: Registry) (held: Wrap) (i: Int) =
    if i == 0
    then held
    else
        let context = Context(registry = registry, depth = i)
        in
            let w = keep(context)(i)
            in
                drive(fresh(i))(w)(i - 1)

let w =
    drive(fresh(5000))(keep(Context(registry = fresh(7), depth = 0))(0))(1000)

let junk = build(1000)([])

Ashes.IO.print(nameOf(w.inner) + " " + w.tag + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
