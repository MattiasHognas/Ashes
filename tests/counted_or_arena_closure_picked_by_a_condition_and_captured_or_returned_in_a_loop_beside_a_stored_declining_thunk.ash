// expect: 122 1! 1! 1!w 1233w 2893 900000used!
// Functions pick, by a condition, a counted or an arena closure over a fresh list and return it,
// or capture the picked closure in the closure they return; a loop calls them 100,000 times and
// the results are read after 1,000 further allocations. Beside a stored declining thunk.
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

let headOf xs =
    (let h =
        match xs with
            | x :: _ -> x
            | [] -> "none"
    in
        given (u: Unit) -> h + "!")

let swapped (n: Int) =
    (let xs = build(n)([])
    in
        let f = headOf(xs)
        in
            let g = countOf(xs)
            in
                if n % 2 == 0
                then g
                else f)

let bothCounted (n: Int) =
    (let xs = build(n)([])
    in
        let f = headOf(xs)
        in
            let g =
                []
                |> build(n + 1)
                |> headOf
            in
                if n % 2 == 0
                then f
                else g)

let wrapped (n: Int) =
    (let r =
        let xs = build(n)([])
        in
            let f = headOf(xs)
            in
                let g = countOf(xs)
                in
                    if n % 2 == 0
                    then f
                    else g
    in
        given (u: Unit) -> r(u) + "w")

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let a = swapped(i % 4)
        in
            let b = bothCounted(i % 4)
            in
                let c = wrapped(i % 4)
                in
                    loop(i - 1)(acc + Ashes.Text.length(a(Unit)) + Ashes.Text.length(b(Unit)) + Ashes.Text.length(c(Unit)))

let s2 = swapped(2)

let s3 = swapped(3)

let b3 = bothCounted(3)

let w2 = wrapped(2)

let w3 = wrapped(3)

let count = noise(1000)

s2(Unit) + " " + s3(Unit) + " " + b3(Unit) + " " + w2(Unit) + " " + w3(Unit) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(loop(100000)(0)) + usedThunk(0) |> Ashes.IO.print
