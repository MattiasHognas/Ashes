// expect: r27 3898
// A let-bound record over the loop's registry is captured by the successor closure in two arms of a
// match and by nothing in the third, which hands the closure parameter on unchanged; the closure the
// loop returns is called after 1,000 further allocations.
// Beside a used declining thunk, whose result's length is added to the printed total.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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
            let label = "L" + Ashes.Text.fromInt(i)
            in
                match i % 3 with
                    | 0 ->
                        drive(fresh(i))(f)(i - 1)
                    | 1 ->
                        drive(fresh(i))(given (k) -> nameOf(context) + Ashes.Text.fromInt(k))(i - 1)
                    | _ ->
                        drive(fresh(i))(given (k) -> nameOf(context) + label + Ashes.Text.fromInt(k))(i - 1)

let g =
    drive(fresh(5000))(given (k) -> "start" + Ashes.Text.fromInt(k))(2000)

let total = noise(1000)(0)

Ashes.IO.print(g(7) + " " + Ashes.Text.fromInt(total + usedLength))
