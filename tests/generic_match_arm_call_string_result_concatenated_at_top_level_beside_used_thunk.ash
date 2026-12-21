// expect: used! aused!bmore??cnone
// Generic closures returning a call's result from a match arm, concatenated at top level. Beside a used generic thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let pick f x n =
    given (_u) ->
        match n with
            | 0 -> f(x)
            | 1 ->
                x
                |> f
                |> f
            | _ -> x

let a =
    pick(given (s: Str) -> s + "!")("used")(0)

let b =
    pick(given (s: Str) -> s + "?")("more")(1)

let c =
    pick(given (s: Str) -> s + "#")("none")(2)

Ashes.IO.print("a" + a(0) + "b" + b(0) + "c" + c(0))
