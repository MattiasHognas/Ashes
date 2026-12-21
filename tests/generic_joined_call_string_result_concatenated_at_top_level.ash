// expect: aused!
// A generic closure joining a call's result with its captured value, read at top level after the call's arena region is reclaimed.
let pick f x flag =
    given (_u) ->
        if flag
        then f(x)
        else x

let pickedThunk =
    pick(given (s: Str) -> s + "!")("used")(true)

Ashes.IO.print("a" + pickedThunk(0))
