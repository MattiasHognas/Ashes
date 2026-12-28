// expect: r2r276 3893
// A let record over the loop parameter, stored in a second record and captured by a closure that the
// successor closure captures in turn, for 1,000 iterations.
type Registry =
    | names: List(Str)

type Context =
    | registry: Registry
    | depth: Int

let nameOf (context: Context) =
    match context.registry with
        | Registry { names = names } ->
            match names with
                | [] -> "none"
                | first :: _ -> first

let fresh (i: Int) = Registry(names = ["r" + Ashes.Text.fromInt(i), "s" + Ashes.Text.fromInt(i)])

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

type Wrap =
    | inner: Context
    | tag: Str

type Outer =
    | wrap: Wrap
    | level: Int

let recursive drive (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f
    else
        let context = Context(registry = registry, depth = i)
        in
            let wrapped = Wrap(inner = context, tag = "t" + Ashes.Text.fromInt(i))
            in
                let probe =
                    given (j) -> nameOf(context) + Ashes.Text.fromInt(j)
                in
                    drive(fresh(i))(given (k) ->
                        nameOf(wrapped.inner) + probe(k) + Ashes.Text.fromInt(Ashes.Text.byteLength(f(k)) % 7))(i - 1)

let g =
    drive(fresh(5000))(given (k) -> "start" + Ashes.Text.fromInt(k))(1000)

let total = noise(1000)(0)

Ashes.IO.print(g(7) + " " + Ashes.Text.fromInt(total))
