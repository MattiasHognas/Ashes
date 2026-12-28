// expect: nonem12?2893 7000nonem12?
// A function returns, by a condition, a closure over a string it built or a closure capturing
// nothing. Only the first is counted, so the caller must not take every result for counted. Both are
// called at once, 1,000 times in a loop, and again after 1,000 further allocations.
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

let first f =
    Unit
    |> f
    |> Ashes.Text.length

let viaIf (n: Int) =
    if n > 0
    then
        let s =
            []
            |> build(n)
            |> joinAll("t")
        in
            given (u: Unit) -> s + "!"
    else
        given (u: Unit) -> "none"

let viaNum (n: Int) =
    match n with
        | 0 ->
            given (u: Unit) -> "zero"
        | _ ->
            let s =
                []
                |> build(n)
                |> joinAll("m")
            in
                let k =
                    given (u: Unit) -> s + "?"
                in k

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + first(viaIf(i % 2)) + first(viaNum(i % 2)))

let a = viaIf(0)

let b = viaNum(2)

let count = noise(1000)

a(Unit) + b(Unit) + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(loop(1000)(0)) + a(Unit) + b(Unit) |> Ashes.IO.print
