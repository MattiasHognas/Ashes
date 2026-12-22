// expect: aused!
// A generic forwarder's closure result, read at top level after the call's arena region is reclaimed.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let v = usedThunk(0)

Ashes.IO.print("a" + v)
