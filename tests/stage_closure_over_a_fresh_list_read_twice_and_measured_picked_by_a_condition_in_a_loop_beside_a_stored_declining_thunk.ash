// expect: 12/12 123/123 2893 400000used!
// A function passes a fresh list twice to a two-argument stage, measures it, and returns by a
// condition that stage's closure or another stage's closure over the list; a loop calls it 100,000
// times and the results are read after 1,000 further allocations. Beside a stored declining thunk.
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

let countOf xs =
    given (u: Unit) ->
        joinAll("")(xs) + Ashes.Text.fromInt(Ashes.Collection.List.length(xs))

let both xs ys =
    given (u: Unit) -> joinAll("")(xs) + "/" + joinAll("")(ys)

// The list is passed twice to a two-argument stage, then its length is read, and the chain ends
// in a condition choosing a stage call's closure or the bound one.
let pickBoth (n: Int) =
    (let xs = build(n)([])
    in
        let g = both(xs)(xs)
        in
            let k = Ashes.Collection.List.length(xs)
            in
                if k > 100
                then countOf(xs)
                else g)

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let f = pickBoth(i % 4)
        in
            loop(i - 1)(acc + Ashes.Text.length(f(Unit)))

let b2 = pickBoth(2)

let b3 = pickBoth(3)

let count = noise(1000)

b2(Unit) + " " + b3(Unit) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(loop(100000)(0)) + usedThunk(0) |> Ashes.IO.print
