// expect: used! used!1
// A generic closure's joined call result on the left of a concatenation whose right operand allocates after the call. Beside a used generic thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let pick f x flag =
    given (_u) ->
        if flag
        then f(x)
        else x

let pickedThunk =
    pick(given (s: Str) -> s + "!")("used")(true)

Ashes.IO.print(pickedThunk(0) + Ashes.Text.fromInt(1))
