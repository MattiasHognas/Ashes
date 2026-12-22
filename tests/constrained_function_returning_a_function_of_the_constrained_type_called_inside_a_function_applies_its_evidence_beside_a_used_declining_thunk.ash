// expect: used! 85ab:abab! 0 56 13060
// A constrained function whose constraint ranges only over the type of the function it returns
// (`make (k: Int) (xs: List(Str)) = let pairUp x = (x + x, tag) in Some(pairUp)`), called inside a
// function at Int, at Float and at Str: the calls were replaced by one copy lowered at the types of
// the parameters, which fix no type for the addition, so the returned function was the stage still
// waiting for its dictionary and its caller crashed. The calls pass their dictionaries, in 0, 2
// and 100 rounds, also inlined into the loop, where no scope binds the function's name. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let make (k: Int) (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in Some(pairUp))

let twice (k: Int) =
    (let add2 x = x + x
    in add2)

let onceInt (n: Int) =
    match make(n)(["a" + Ashes.Text.fromInt(n)]) with
        | Some(f) ->
            match f(n + noise(5)([]) - 5) with
                | (v, t) -> v + Ashes.Text.byteLength(t)
        | None -> 0

let onceFloat (n: Int) =
    match make(n)(["a" + Ashes.Text.fromInt(n)]) with
        | Some(f) ->
            match f(1.5) with
                | (v, t) ->
                    Ashes.Text.byteLength(t) + (if v > 2.5
                    then 10
                    else 0)
        | None -> 0

let onceStr (n: Int) =
    match make(n)(["a" + Ashes.Text.fromInt(n)]) with
        | Some(f) ->
            match f("s" + Ashes.Text.fromInt(n)) with
                | (v, t) -> Ashes.Text.byteLength(v + t) + twice(n)(1)
        | None -> 0

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + onceInt(n) + onceFloat(n) + onceStr(n))

let show (n: Int) =
    Ashes.Text.fromInt(twice(n)(4)) + Ashes.Text.fromInt(noise(5)([])) + "ab:" + twice(n)("ab") + "!"

Ashes.IO.print(usedThunk(0) + " " + show(1) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(2)(0)) + " " + Ashes.Text.fromInt(loop(100)(0)))
