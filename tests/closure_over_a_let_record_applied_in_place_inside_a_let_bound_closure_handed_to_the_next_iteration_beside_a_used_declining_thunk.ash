// expect: r5000262022242621232520222476 3893 5
// Beside a used thunk whose closure type the closure data gate declines.
// A let-bound closure applies, in place, a closure over the iteration's let-bound record over a
// parameter; it is called and is the next iteration's closure. The inner closure lives on the
// stack frame of each run, so the record's references are released once the back edge has
// copied the outer closure.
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
            let h =
                given (k) ->
                    ((given (j) -> nameOf(context) + Ashes.Text.fromInt(j)))(k) + Ashes.Text.fromInt(Ashes.Text.byteLength(f(k)) % 7)
            in
                let s = h(2)
                in drive(Registry(names = [s]))(h)(i - 1)

let g =
    drive(fresh(5000))(given (k) -> "start" + Ashes.Text.fromInt(k))(12)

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
