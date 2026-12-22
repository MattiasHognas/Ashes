// expect: r47 3898
// A let-bound record over the loop's registry is read directly on the iterations that hand the closure
// parameter on unchanged and captured by the successor closure on the others; the closure the loop
// returns is called after 1,000 further allocations.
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
            if i % 2 == 0
            then
                let checked = nameOf(context)
                in
                    drive(fresh(i + Ashes.Text.byteLength(checked)))(f)(i - 1)
            else
                if i % 5 == 0
                then
                    drive(fresh(i))(f)(i - 1)
                else
                    drive(fresh(i))(given (k) -> nameOf(context) + Ashes.Text.fromInt(k))(i - 1)

let g =
    drive(fresh(5000))(given (k) -> "start" + Ashes.Text.fromInt(k))(2001)

let total = noise(1000)(0)

Ashes.IO.print(g(7) + " " + Ashes.Text.fromInt(total + usedLength))
