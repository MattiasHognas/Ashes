// expect: t1233 t123t1233 t1233 123 t123! c123!3 2893 2350000used!
// A match over a call's result (a pair, a list, a pair holding a closure) returns a closure that
// captured a part of it, directly, bound in the arm first, or built by a call; the match releases
// the result, and the closures are called 100,000 times in a loop and after 1,000 further
// allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let shout (s: Str) =
    given (u: Unit) -> s + "!"

let textPair (n: Int) =
    ([]
    |> build(n)
    |> joinAll("t"), n)

let closurePair (n: Int) =
    (let r =
        []
        |> build(n)
        |> joinAll("c")
        |> shout
    in (r, n))

// The returned closure is the arm itself.
let overText (n: Int) =
    match textPair(n) with
        | (c, m) ->
            given (u: Unit) -> c + Ashes.Text.fromInt(m)

// The returned closure is bound in the arm first.
let overBoundText (n: Int) =
    match textPair(n) with
        | (c, m) ->
            let d = c
            in
                let k =
                    given (u: Unit) -> d + c + Ashes.Text.fromInt(m)
                in k

// The matched pair is let-bound.
let overLetPair (n: Int) =
    (let p = textPair(n)
    in
        match p with
            | (c, m) ->
                given (u: Unit) -> c + Ashes.Text.fromInt(m))

let overList (n: Int) =
    match build(n)([]) with
        | c :: rest ->
            given (u: Unit) -> joinAll(c)(rest)
        | [] ->
            given (u: Unit) -> "none"

// A call builds the returned closure over the part.
let overCall (n: Int) =
    match textPair(n) with
        | (c, _) -> shout(c)

let overClosure (n: Int) =
    match closurePair(n) with
        | (c, m) ->
            given (u: Unit) -> c(Unit) + Ashes.Text.fromInt(m)

let size f =
    Unit
    |> f
    |> Ashes.Text.length

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + size(overText(i % 4)) + size(overBoundText(i % 4)) + size(overLetPair(i % 4)) + size(overList(i % 4)) + size(overCall(i % 4)) + size(overClosure(i % 4)))

let a = overText(3)

let b = overBoundText(3)

let c = overLetPair(3)

let d = overList(3)

let e = overCall(3)

let f = overClosure(3)

let count = noise(1000)

a(Unit) + " " + b(Unit) + " " + c(Unit) + " " + d(Unit) + " " + e(Unit) + " " + f(Unit) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(loop(100000)(0)) + usedThunk(0) |> Ashes.IO.print
