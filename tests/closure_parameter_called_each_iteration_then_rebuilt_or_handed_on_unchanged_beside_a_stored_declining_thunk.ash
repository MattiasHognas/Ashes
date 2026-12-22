// expect: r210 3898
// Each iteration calls the closure parameter, then either hands it on unchanged or rebuilds it over a
// let-bound record holding the loop's registry; the last one is called after 1,000 further allocations.
// Beside a used declining thunk, whose result's length is added to the printed total.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let usedLength =
    Unit
    |> usedThunk
    |> Ashes.Text.byteLength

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

let recursive drive (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then f
    else
        let context = Context(registry = registry, depth = i)
        in
            let seen =
                i
                |> f
                |> Ashes.Text.byteLength
            in
                if (i + seen) % 3 == 0
                then
                    drive(fresh(i))(f)(i - 1)
                else
                    drive(fresh(i))(given (k) -> nameOf(context) + Ashes.Text.fromInt(k + seen))(i - 1)

let g =
    drive(fresh(5000))(given (k) -> "start" + Ashes.Text.fromInt(k))(2000)

let total = noise(1000)(0)

Ashes.IO.print(g(7) + " " + Ashes.Text.fromInt(total + usedLength))
