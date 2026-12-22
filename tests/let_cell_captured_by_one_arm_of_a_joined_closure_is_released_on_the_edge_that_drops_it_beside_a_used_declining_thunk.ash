// expect: used! start7 r50007 r27 r27 | start7 r50007 r27 r27 | 3893
// A loop binds `context`, a cell holding a retain of the registry parameter, and joins a stage
// closure (one arm) with a closure over the context (the other arm) into `g`. The even edge hands
// on `f` and drops `g`; the odd edge hands on `g`. On the even edge nothing can call `g` again, so
// the context's retain is released there as on the odd edge. Loops of 0, 1, 2 and 100,000
// iterations, each result read twice after 1,000 further allocations.
// Beside a used declining thunk: the thunk's closure is only called, never stored.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

let emit (tag: Str) (r: Registry) (k: Int) = tag + nameOf(Context(registry = r, depth = k)) + Ashes.Text.fromInt(k)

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
                if i % 3 == 0
                then
                    i + 7
                    |> fresh
                    |> emit("p")
                else
                    given (k) -> nameOf(context) + Ashes.Text.fromInt(k)
            in
                if i % 2 == 0
                then
                    drive(fresh(i))(f)(i - 1)
                else
                    drive(fresh(i))(g)(i - 1)

let start (n: Int) =
    drive(fresh(5000))(given (k) -> "start" + Ashes.Text.fromInt(k))(n)

let results = [start(0), start(1), start(2), start(100000)]

let total = noise(1000)(0)

let shown =
    results
    |> Ashes.Collection.List.map(given (g) -> g(7))
    |> Ashes.Text.join(" ")

let again =
    results
    |> Ashes.Collection.List.map(given (g) -> g(7))
    |> Ashes.Text.join(" ")

Ashes.IO.print(usedThunk(0) + " " + shown + " | " + again + " | " + Ashes.Text.fromInt(total))
