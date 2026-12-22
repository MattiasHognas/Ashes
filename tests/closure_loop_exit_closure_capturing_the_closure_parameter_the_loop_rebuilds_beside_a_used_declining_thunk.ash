// expect: used! [<v1-long-enough>]v2-long-enoughv1-long-enough|<a><>b|1000
// A loop rebuilds its closure parameter as a fresh closure on every iteration and returns a closure
// capturing it: the exit releases nothing the returned closure still calls. Run after 1,000 further
// allocations.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let mk (n: Int) = "v" + Ashes.Text.fromInt(n) + "-long-enough"

let recursive carried (n: Int) (s: Str) (f: Str -> Str) =
    if n == 0
    then
        given (x) -> f("<" + x + ">") + s
    else
        carried(n - 1)(mk(n))(given (x) -> "[" + x + "]" + s)

let recursive doubled (n: Int) (f: Str -> Str) =
    if n == 0
    then f
    else
        doubled(n - 1)(given (x) -> f(x) + f("") + "b")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let g =
    carried(3)("start")(given (x) -> x)

let h =
    doubled(1)(given (x) -> "<" + x + ">")

let churned = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + g("v1-long-enough") + "|" + h("a") + "|" + Ashes.Text.fromInt(churned))
