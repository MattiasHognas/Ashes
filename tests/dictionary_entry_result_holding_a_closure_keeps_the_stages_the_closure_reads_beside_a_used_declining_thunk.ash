// expect: used! 40t1 1000 40t1
// A top-level value bound to a constrained function's result (`l = make(..)`, a function holding
// a constrained local wrapped in `Some` by a constrained inner function) is a dictionary entry: the
// call `l(1)` applies it to its evidence and then its argument. The closure in the `Some` is built
// by the last stage from that stage's own captures, so the caller copies the result into the arena
// before it releases the stages: it is called after further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (tag: Str) =
    (let pairUp x = (x + x, tag)
    in
        let wrapIn x = Some(pairUp)
        in wrapIn)

let l = make("t" + Ashes.Text.fromInt(1))

let call (r: Maybe(Int -> (Int, Str))) =
    match r with
        | Some(f) ->
            match f(20) with
                | (v, t) -> Ashes.Text.fromInt(v) + t
        | None -> "none"

let kept = l(1)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + call(kept) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + call(l(2)))
