// expect: aused! used!b
// A generic forwarder's closure result, read at top level after the call's arena region is reclaimed.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let both = ("a" + usedThunk(0), usedThunk(1) + "b")

match both with
    | (l, r) -> Ashes.IO.print(l + " " + r)
