// expect: used!1
// A generic closure's joined call result on the left of a concatenation whose right operand allocates after the call.
let pick f x flag =
    given (_u) ->
        if flag
        then f(x)
        else x

let pickedThunk =
    pick(given (s: Str) -> s + "!")("used")(true)

Ashes.IO.print(pickedThunk(0) + Ashes.Text.fromInt(1))
