// expect: used! direct 0=0 1=10 2=24 1000=15890 through 0=0 1=17 2=40 1000=22894
// A function returning a pair with a closure that one branch builds on the counted heap, around a
// call's closure, beside a branch whose pair holds a closure literal and stays in the arena: the
// pair written as the branch itself was not seen as the function's own, and one the return made its
// own was not announced to a caller reaching the function through another (`run f = f(3)`), which
// copied it and left the original. Each pair is kept in a list and read after 1,000 further
// allocations.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | h :: r -> sumLen(r)(acc + Ashes.Text.byteLength(h))

let counter (n: Int) =
    (let names = churn(n)([])
    in
        given (x: Int) -> x + sumLen(names)(0))

let run f = f(3)

let use p =
    match p with
        | (f, s) -> f(1) + Ashes.Text.byteLength(s)

let written (i: Int) =
    if i % 2 == 0
    then
        (given (x: Int) -> x + 3, "3ab")
    else (counter(i % 7), Ashes.Text.fromInt(i) + "ab")

let named (i: Int) =
    if i % 2 == 0
    then
        (given (x: Int) -> x + 3, "3ab")
    else
        let f = counter(i % 7)
        in (f, Ashes.Text.fromInt(i) + "ab")

let staged (i: Int) (n: Int) =
    if i % 2 == 0
    then
        (given (x: Int) -> x + n, "3ab")
    else (counter(i % 7), Ashes.Text.fromInt(i) + "ab")

let recursive useAll ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> useAll(rest)(acc + use(p))

let recursive direct (i: Int) acc =
    if i <= 0
    then acc
    else direct(i - 1)(written(i) :: named(i) :: acc)

let recursive through (i: Int) acc =
    if i <= 0
    then acc
    else
        through(i - 1)(run(staged(i)) :: run(given (n: Int) -> named(i + n)) :: run(given (n: Int) ->
            if i % 2 == 0
            then
                (given (x: Int) -> x + n, "3ab")
            else (counter(i % 7), "3ab")) :: acc)

let shown (n: Int) ps =
    (let k =
        sumLen(churn(1000)([]))(0)
    in Ashes.Text.fromInt(n) + "=" + Ashes.Text.fromInt(useAll(ps)(0) + k - k))

Ashes.IO.print(usedThunk(0) + " direct " + shown(0)(direct(0)([])) + " " + shown(1)(direct(1)([])) + " " + shown(2)(direct(2)([])) + " " + shown(1000)(direct(1000)([])) + " through " + shown(0)(through(0)([])) + " " + shown(1)(through(1)([])) + " " + shown(2)(through(2)([])) + " " + shown(1000)(through(1000)([])))
