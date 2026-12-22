// expect: r23 3893 5
// Beside a used thunk whose closure type the closure data gate declines.
// A closure over the iteration's let-bound record over a parameter is the next iteration's
// closure on one back edge and is captured by a new closure on the other. Each edge accounts
// only for the uses on its own path, and releases the record's references after its copy.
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
            let probe =
                given (j) -> nameOf(context)
            in
                if i % 3 == 0
                then
                    drive(fresh(i))(probe)(i - 1)
                else
                    drive(fresh(i))(given (k) ->
                        probe(k) + Ashes.Text.fromInt(Ashes.Text.byteLength(f(k)) % 7))(i - 1)

let g =
    drive(fresh(5000))(given (k) -> "start" + Ashes.Text.fromInt(k))(2000)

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
