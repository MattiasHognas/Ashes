// expect: r283 3893 5
// Beside a used thunk whose closure type the closure data gate declines.
// A closure over the iteration's let-bound record is stored in a tuple and read back by a pattern;
// one back edge hands the element itself to the next iteration, the other a closure capturing it.
// The element is the iteration's own closure, so the position is counted and both edges copy it.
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
                given (j) -> nameOf(context) + Ashes.Text.fromInt(j)
            in
                let p = (probe, i)
                in
                    match p with
                        | (h, n) ->
                            if i % 2 == 0
                            then
                                drive(fresh(i))(h)(i - 1)
                            else
                                drive(fresh(i))(given (k) ->
                                    h(n + k) + Ashes.Text.fromInt(Ashes.Text.byteLength(f(k)) % 7))(i - 1)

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
