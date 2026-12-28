// expect: r2r27 3893 5
// Beside a used thunk whose closure type the closure data gate declines.
// Each iteration hands the next one a fresh closure over its let-bound record, and the exit
// returns a closure capturing the last one. The exit closure holds its own reference, so the
// counted slot releases each replaced closure and its record at the back edge.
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

let recursive drive (registry: Registry) (acc: Str) (f: Int -> Str) (i: Int) =
    if i == 0
    then
        given (k: Int) -> acc + f(k)
    else
        let context = Context(registry = registry, depth = i)
        in
            let h =
                given (k) -> nameOf(context) + Ashes.Text.fromInt(k)
            in
                drive(fresh(i))(nameOf(context))(h)(i - 1)

let g =
    drive(fresh(5000))("start")(given (k) -> "start" + Ashes.Text.fromInt(k))(2000)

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
