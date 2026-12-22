// expect: used! aused!3975xxxx0yyyyyyaused!3975xxxx1yyyyyy
// Two nested generic closures joining a call's result, read inside a function after arena allocations of its own. Beside a used generic thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

type R =
    | name: Str
    | n: Int

let inner f x flag =
    given (_u) ->
        if flag
        then f(x)
        else x

let pick f x flag =
    given (u) ->
        if flag
        then inner(f)(x)(flag)(u)
        else x

let t =
    pick(given (s: Str) -> s + "!")("used")(true)

let recursive filler n acc =
    if n == 0
    then acc
    else filler(n - 1)((n, n + 1, n + 2) :: acc)

let recursive total xs =
    match xs with
        | [] -> 0
        | (a, b, c) :: rest -> a + b + c + total(rest)

let use (n: Int) =
    (let v = t(n)
    in
        let w = filler(50)([])
        in
            let w2 = ["xxxx" + Ashes.Text.fromInt(n), "yyyyyy"]
            in
                "a" + v + Ashes.Text.fromInt(total(w)) + Ashes.Text.join("")(w2))

Ashes.IO.print(use(0) + use(1))
