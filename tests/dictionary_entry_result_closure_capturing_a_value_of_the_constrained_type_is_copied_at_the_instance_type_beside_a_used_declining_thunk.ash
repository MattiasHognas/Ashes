// expect: used! 21t1 ps7t1 1000 22t1 pq8t1 420
// A dictionary entry's call returns `Some(f)` where `f` captures the stage's argument, a value of
// the constrained type (`x : a`), beside the stage's captured string. The caller knows the type the
// variable stands for (Int, Str), so it copies the closure into the arena with that capture copied
// at that type, and releases the stages behind the result: read after further allocations, at two
// instances of the one closure, and on every step of a loop.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (tag: Str) =
    (let wrapIn x =
        Some(given (y) -> (y + x, tag))
    in wrapIn)

let l = make("t" + Ashes.Text.fromInt(1))

let callInt (r: Maybe(Int -> (Int, Str))) =
    match r with
        | Some(f) ->
            match f(20) with
                | (v, t) -> Ashes.Text.fromInt(v) + t
        | None -> "none"

let callStr (r: Maybe(Str -> (Str, Str))) =
    match r with
        | Some(f) ->
            match f("p") with
                | (v, t) -> v + t
        | None -> "none"

let kept = l(1)

let keptStr = l("s" + Ashes.Text.fromInt(7))

let noise = churn(1000)([])

let recursive loop (step: Int -> Int) n acc =
    if n == 0
    then acc
    else loop(step)(n - 1)(acc + step(n))

let use (r: Maybe(Int -> (Int, Str))) (n: Int) =
    match r with
        | Some(f) ->
            match f(n) with
                | (v, t) ->
                    if t == "t1"
                    then v
                    else 0
        | None -> 0

Ashes.IO.print(usedThunk(Unit) + " " + callInt(kept) + " " + callStr(keptStr) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + callInt(l(2)) + " " + callStr(l("q" + Ashes.Text.fromInt(8))) + " " + Ashes.Text.fromInt(loop(given (n) ->
    use(l(n))(n))(20)(0)))
