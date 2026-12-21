// expect: used! r21000
// A let-bound arena record holding the loop parameter is captured by a closure handed on only on
// odd iterations; even iterations keep the earlier closure. Run after 1,000 further allocations.
// Beside a used declining thunk, called once and printed first.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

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

let recursive drive (registry: Registry) (f: Int -> Str) (i: Int) =
    if i == 0
    then
        let junk = build(1000)([])
        in
            junk
            |> Ashes.Collection.List.length
            |> f
    else
        let context = Context(registry = registry, depth = i)
        in
            if i % 2 == 0
            then
                drive(fresh(i))(f)(i - 1)
            else
                drive(fresh(i))(given (k) -> nameOf(context) + Ashes.Text.fromInt(k))(i - 1)

1001
|> drive(fresh(5000))(given (k) -> "start")
|> Ashes.IO.print
