// As the closure test beside it, with an unused helper that declines the closure gate.
// expect: r20 1000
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

let recursive drive (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f(0)
    else
        let context = Context(registry = registry, depth = i)
        in
            drive(fresh(i))(given (k) -> nameOf(context) + Ashes.Text.fromInt(k))(i - 1)

let thunk f x =
    given (_u) -> f(x)

let s =
    drive(fresh(5000))(given (k) -> "start")(1000)

let junk = build(1000)([])

Ashes.IO.print(s + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
