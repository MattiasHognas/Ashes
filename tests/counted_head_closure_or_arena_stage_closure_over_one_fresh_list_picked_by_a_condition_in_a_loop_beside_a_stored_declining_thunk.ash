// expect: 123/123 1! 1233 2893 725000used!
// A function returns, by a condition, a counted closure over a fresh list's head or an arena
// closure a stage builds over the list; another returns a stage closure over a fresh list it also
// passed twice to a two-argument stage and measured. A loop calls both 100,000 times and the
// results are read after 1,000 further allocations. Beside a stored declining thunk (no used twin:
// with the closure type admitted, the counted join keeps the list, a separate open shape).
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

let headOf xs =
    (let h =
        match xs with
            | x :: _ -> x
            | [] -> "none"
    in
        given (u: Unit) -> h + "!")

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

// A condition returns a counted closure over the list's head or an arena closure over the list.
let pickHead (n: Int) =
    (let xs = build(n)([])
    in
        let f = headOf(xs)
        in
            let g = countOf(xs)
            in
                if n % 2 == 0
                then f
                else g)

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let f = pickBoth(i % 4)
        in
            let h = pickHead(i % 4)
            in
                loop(i - 1)(acc + Ashes.Text.length(f(Unit)) + Ashes.Text.length(h(Unit)))

let b3 = pickBoth(3)

let h2 = pickHead(2)

let h3 = pickHead(3)

let count = noise(1000)

b3(Unit) + " " + h2(Unit) + " " + h3(Unit) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(loop(100000)(0)) + usedThunk(0) |> Ashes.IO.print
