// expect: used! t1s40t1 c 1000 t1s40t1 b3 c b3 900
// A top-level value bound to a constrained function's result is a dictionary entry whose call
// returns a constructor holding a string and a closure the last stage built over its own captures.
// The caller rebuilds the constructor in the arena, the string copied and the closure copied with
// its captures, and releases the stages behind it: the result is read after further allocations,
// at a type left open (`kept`, `zero`, `counted`), at a concrete one, and on every step of a loop.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Entry =
    | Both(Str, Int -> (Int, Str))
    | Count(Int)
    | Nothing

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (tag: Str) =
    (let pairUp x = (x + x, tag)
    in
        let wrapIn x =
            if x == x + x
            then Nothing
            else
                if tag == "t9"
                then Count(3)
                else Both(tag + "s")(pairUp)
        in wrapIn)

let l = make("t" + Ashes.Text.fromInt(1))

let l9 = make("t" + Ashes.Text.fromInt(9))

let call (r: Entry) =
    match r with
        | Both(s, f) ->
            match f(20) with
                | (v, t) -> s + Ashes.Text.fromInt(v) + t
        | Count(n) -> "b" + Ashes.Text.fromInt(n)
        | Nothing -> "c"

let use (r: Entry) (n: Int) =
    match r with
        | Both(s, f) ->
            match f(n) with
                | (v, t) ->
                    if t == "t1"
                    then v
                    else 0
        | Count(m) -> m
        | Nothing -> 0

let recursive loop (step: Int -> Int) n acc =
    if n == 0
    then acc
    else loop(step)(n - 1)(acc + step(n))

let kept = l(1)

let zero = l(0)

let counted = l9(1)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + call(kept) + " " + call(zero) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + call(l(2)) + " " + call(l9(2)) + " " + call(l(0)) + " " + call(counted) + " " + Ashes.Text.fromInt(loop(given (n) ->
    use(l(n))(n) + use(l9(n))(n) + use(l(n + 1))(n))(20)(0)))
