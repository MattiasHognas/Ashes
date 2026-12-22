// expect: 122 <123 2893 250000used!
// A function returns, by a condition, a closure literal over a fresh list or the closure a stage
// function builds over the same list; a loop calls it 100,000 times and the results are read after
// 1,000 further allocations. Beside a stored declining thunk: both closures stay in the arena.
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

let same x = x

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let countOf xs =
    given (u: Unit) ->
        joinAll("")(xs) + Ashes.Text.fromInt(Ashes.Collection.List.length(xs))

let pick (n: Int) =
    (let xs = build(n)([])
    in
        let g = countOf(xs)
        in
            if n % 2 == 0
            then g
            else
                given (u: Unit) -> joinAll("<")(xs))

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let f = pick(i % 4)
        in
            loop(i - 1)(acc + Ashes.Text.length(f(Unit)))

let n2 = pick(2)

let n3 = pick(3)

let count = noise(1000)

n2(Unit) + " " + n3(Unit) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(loop(100000)(0)) + usedThunk(0) |> Ashes.IO.print
