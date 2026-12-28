// expect: r500011111111111111111117 3893 5
// Beside a used thunk whose closure type the closure data gate declines.
// A let-bound closure over the iteration's let-bound record over a parameter is called, and is
// the next iteration's closure on one back edge. The call reads the closure's header; the
// record's references are released once the back edge has copied the closure.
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

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let recursive drive (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f
    else
        let context = Context(registry = registry, depth = i)
        in
            let g =
                given (k) -> nameOf(context) + Ashes.Text.fromInt(k)
            in
                let s = g(1)
                in
                    if i % 2 == 0
                    then drive(Registry(names = [s, s + "x"]))(f)(i - 1)
                    else drive(Registry(names = [s]))(g)(i - 1)

let g =
    drive(fresh(5000))(given (k) -> "start" + Ashes.Text.fromInt(k))(20)

let total = noise(1000)(0)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let usedLength =
    Unit
    |> usedThunk
    |> Ashes.Text.byteLength

Ashes.IO.print(g(7) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(usedLength))
