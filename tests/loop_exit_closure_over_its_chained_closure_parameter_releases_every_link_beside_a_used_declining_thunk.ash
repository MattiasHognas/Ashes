// expect: r23r23 r23r23 3893 5
// Beside a used thunk whose closure type the closure data gate declines.
// Every iteration hands the next one a closure over the iteration's let-bound record that calls
// the closure it was given, and the exit returns a closure capturing the last link and the string
// parameter. The exit closure takes its own reference to the chain, so the loop's slot is counted
// and every link and record is released with the result after its last call.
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
                given (k) ->
                    nameOf(context) + Ashes.Text.fromInt(Ashes.Text.byteLength(f(k)) % 7)
            in
                drive(fresh(i))(h(2))(h)(i - 1)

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

Ashes.IO.print(g(7) + " " + g(8) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(usedLength))
