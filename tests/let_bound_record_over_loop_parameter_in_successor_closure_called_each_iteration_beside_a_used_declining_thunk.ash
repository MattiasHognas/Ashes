// expect: used! r26788 1000
// A let-bound arena record holding the loop parameter is captured by the closure handed to the next
// iteration, which calls the earlier closure; the result is read after 1,000 further allocations.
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

let recursive drive (registry: Registry) (f: Int -> Str) (acc: Int) (i: Int) =
    if i == 0
    then f(acc)
    else
        let context = Context(registry = registry, depth = i)
        in
            drive(fresh(i))(given (k) -> nameOf(context) + Ashes.Text.fromInt(k))(acc + Ashes.Text.length(f(i)))(i - 1)

let s =
    drive(fresh(5000))(given (k) -> "start")(0)(1000)

let junk = build(1000)([])

Ashes.IO.print(s + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
