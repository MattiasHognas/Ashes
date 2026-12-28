// expect: used! 42 1000 840 440 7
// A constrained binding's value is a dictionary entry, a counted closure taking the binding's
// dictionary first. A function defined after it (`once`, `step`) captures the entry `l`, and a
// result closure built inside a constrained body (`given (y) -> pairUp(y + x)`) captures the
// entry `pairUp`: each arena closure stores an arena copy of the entry it captures, made by the
// entry label's own twin, so the counted entry is released by its scope and the stages behind the
// result are released on every step of a loop and after further allocations.
// Beside a used declining thunk.
let thunk g x =
    given (_u) -> g(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (tag: Str) =
    (let pairUp x = (x + x, tag)
    in
        let wrapIn x =
            Some(given (y) -> pairUp(y + x))
        in wrapIn)

let makePair (tag: Str) =
    (let pairUp x = (x + x, tag)
    in pairUp)

let l = make("t" + Ashes.Text.fromInt(1))

let p = makePair("u" + Ashes.Text.fromInt(2))

let use (r: Maybe(Int -> (Int, Str))) (n: Int) =
    match r with
        | Some(f) ->
            match f(n) with
                | (v, t) ->
                    if t == "t1"
                    then v
                    else 0
        | None -> 0

let step n =
    use(l(n))(n)

let once n =
    match p(n) with
        | (v, t) ->
            if t == "u2"
            then v + 1
            else 0

let recursive loop (s: Int -> Int) n acc =
    if n == 0
    then acc
    else loop(s)(n - 1)(acc + s(n))

let kept = l(1)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(use(kept)(20)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Text.fromInt(loop(step)(20)(0)) + " " + Ashes.Text.fromInt(loop(once)(20)(0)) + " " + Ashes.Text.fromInt(once(3)))
