// expect: used! 5
// The length of a generic closure's joined call result, read at top level after the call's arena region is reclaimed. Beside a used generic thunk.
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

let usedLength =
    0
    |> pickedThunk
    |> Ashes.Text.length

usedLength
|> Ashes.Text.fromInt
|> Ashes.IO.print
