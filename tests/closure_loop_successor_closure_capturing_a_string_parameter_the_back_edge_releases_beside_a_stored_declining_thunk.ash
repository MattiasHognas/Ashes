// expect: used! <v1-long-enough>v2-long-enough|1000
// A loop hands its next iteration a closure literal capturing its string parameter, which the back
// edge releases: the closure holds a reference of its own. Run after 1,000 further allocations.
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

let mk (n: Int) = "v" + Ashes.Text.fromInt(n) + "-long-enough"

let recursive carried (n: Int) (s: Str) (f: Str -> Str) =
    if n == 0
    then f
    else
        carried(n - 1)(mk(n))(given (x) -> "<" + x + ">" + s)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let g =
    carried(3)("start")(given (x) -> x)

let churned = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + g("v1-long-enough") + "|" + Ashes.Text.fromInt(churned))
