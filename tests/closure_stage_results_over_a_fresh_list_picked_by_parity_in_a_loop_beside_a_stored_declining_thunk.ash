// expect: 0 11 122 2893 250000
// A function builds two closures over one fresh list, one through a generic identity, and returns
// one of them by a condition; a loop calls the function 100,000 times, so each list must be
// released when the closure that read it is. Beside a used declining thunk.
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
        let f =
            xs
            |> countOf
            |> same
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
        let f = pick(i % 4)
        in
            loop(i - 1)(acc + Ashes.Text.length(f(Unit)))

let n0 = pick(0)

let n1 = pick(1)

let n2 = pick(2)

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

n0(Unit) + " " + n1(Unit) + " " + n2(Unit) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(loop(100000)(0)) |> Ashes.IO.print
