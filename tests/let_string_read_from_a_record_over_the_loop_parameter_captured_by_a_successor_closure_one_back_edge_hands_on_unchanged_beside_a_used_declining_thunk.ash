// expect: r43 3893 used!
// The successor closure over a let-bound string read out of a record over the loop parameter, one
// back edge handing the previous closure on unchanged, beside a used declining thunk.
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

let apply (h: Int -> Str) (n: Int) = h(n)

let recursive drive (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f
    else
        let context = Context(registry = registry, depth = i)
        in
            let probe =
                given (j) -> nameOf(context)
            in
                let s = probe(i)
                in
                    if i % 2 == 0
                    then
                        drive(fresh(i))(given (k) ->
                            s + Ashes.Text.fromInt(Ashes.Text.byteLength(f(k)) % 7))(i - 1)
                    else drive(Registry(names = [s, probe(i + 1)]))(f)(i - 1)

let g =
    drive(fresh(5000))(given (k) -> "start" + Ashes.Text.fromInt(k))(1001)

let total = noise(1000)(0)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

Ashes.IO.print(g(7) + " " + Ashes.Text.fromInt(total) + " " + usedThunk(Unit))
