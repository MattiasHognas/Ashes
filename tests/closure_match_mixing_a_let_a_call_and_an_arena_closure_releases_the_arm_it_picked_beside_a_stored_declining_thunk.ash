// expect: none! 1! 12344 1! 12344 11746used!
// A match returns a counted closure a let holds, an arena closure over the list the let read, or the
// closure a call returns; it is called at once, bound and called twice, or after 1,000 allocations.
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

let headOf xs =
    (let h =
        match xs with
            | x :: _ -> x
            | [] -> "none"
    in
        given (u: Unit) -> h + "!")

let countOf xs =
    given (u: Unit) ->
        joinAll("")(xs) + Ashes.Text.fromInt(Ashes.Collection.List.length(xs))

let mk (n: Int) =
    []
    |> build(n)
    |> headOf

let matched (n: Int) =
    (let xs = build(n)([])
    in
        let f = headOf(xs)
        in
            match n % 3 with
                | 0 -> f
                | 1 -> countOf(xs)
                | _ -> mk(n))

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let c = matched(i % 6)
        in
            loop(i - 1)(acc + Ashes.Text.length(c(Unit) + c(Unit)) + Ashes.Text.length(matched(i % 7)(Unit)))

let c0 = matched(0)

let c3 = matched(3)

let c4 = matched(4)

let c5 = matched(5)

let z = noise(1000)

c0(Unit) + " " + c3(Unit) + " " + c4(Unit) + " " + c5(Unit) + " " + c4(Unit) + " " + Ashes.Text.fromInt(z + loop(1000)(0)) + usedThunk(0) |> Ashes.IO.print
