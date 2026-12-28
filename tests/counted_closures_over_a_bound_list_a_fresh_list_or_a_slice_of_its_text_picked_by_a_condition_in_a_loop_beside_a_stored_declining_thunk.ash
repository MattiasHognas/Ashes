// expect: 1! 1! ? 2893 375000used!
// Functions return counted closures over a bound list, over a fresh list passed straight to the
// closure's builder, or over a slice of the list's own text; a loop calls them 100,000 times and the
// results are read after 1,000 further allocations. Beside a stored declining thunk.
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

let restOfHead xs =
    (let h =
        match xs with
            | x :: _ ->
                match Ashes.Text.unconsText(x) with
                    | Some((_, r)) -> r
                    | None -> "e"
            | [] -> "none"
    in
        given (u: Unit) -> h + "?")

// Both closures are counted: one over the bound list, one over a fresh list passed straight to it.
let picked (n: Int) =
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

// The closure holds the rest of the list's head, a slice of the list's own text.
let sliced (n: Int) =
    (let xs = build(n + 12)([])
    in
        let f = restOfHead(xs)
        in f)

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let a = picked(i % 4)
        in
            let b = sliced(i % 4)
            in
                loop(i - 1)(acc + Ashes.Text.length(a(Unit)) + Ashes.Text.length(b(Unit)))

let p2 = picked(2)

let p3 = picked(3)

let s3 = sliced(3)

let count = noise(1000)

p2(Unit) + " " + p3(Unit) + " " + s3(Unit) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(loop(100000)(0)) + usedThunk(0) |> Ashes.IO.print
