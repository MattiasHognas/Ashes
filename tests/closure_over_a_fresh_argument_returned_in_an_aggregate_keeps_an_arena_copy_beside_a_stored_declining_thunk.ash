// expect: c123!3 12344!3 12331233 0!0 1000 0,13,29,145000 used!
// A let bound to a closure built over a fresh string or list is returned inside a pair or a list,
// taken out by a match and captured by another closure. The closure's type is declined as counted
// data, since a list keeps the thunk's closures, so nothing released the argument the closure had
// captured: it was left behind at every call. The closure captures an arena copy and the argument is
// released at the call. Bound directly, picked by a condition from two inner lets and passed on
// through a function, in loops of zero, one, two and many iterations, with the top-level closures
// read after a thousand further allocations. Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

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

let shout (s: Str) =
    given (u: Unit) -> s + "!"

let countOf xs =
    given (u: Unit) ->
        joinAll("")(xs) + Ashes.Text.fromInt(Ashes.Collection.List.length(xs))

let textPair (n: Int) =
    (let r =
        []
        |> build(n)
        |> joinAll("c")
        |> shout
    in (r, n))

let overText (n: Int) =
    match textPair(n) with
        | (c, m) ->
            given (u: Unit) -> c(Unit) + Ashes.Text.fromInt(m)

let pickedPair (n: Int) =
    (let r =
        let xs = build(n)([])
        in
            let f = countOf(xs)
            in
                let g =
                    []
                    |> build(n + 1)
                    |> countOf
                in
                    if n % 2 == 0
                    then f
                    else g
    in (r, n))

let overPicked (n: Int) =
    match pickedPair(n) with
        | (c, m) ->
            given (u: Unit) -> c(u) + "!" + Ashes.Text.fromInt(m)

let listed (n: Int) =
    (let r =
        []
        |> build(n)
        |> countOf
        |> same
    in [r, r])

let overListed (n: Int) =
    match listed(n) with
        | a :: b :: _ ->
            given (u: Unit) ->
                joinAll(a(u))([[]
                |> build(n)
                |> joinAll(""), Ashes.Text.fromInt(Ashes.Text.byteLength(b(u)) - 1)])
        | _ ->
            given (u: Unit) -> "none"

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let a = overText(i % 4)
        in
            let b = overPicked(i % 4)
            in
                let c = overListed(i % 4)
                in
                    loop(i - 1)(acc + Ashes.Text.byteLength(a(Unit)) + Ashes.Text.byteLength(b(Unit)) + Ashes.Text.byteLength(c(Unit)))

let t3 = overText(3)

let p3 = overPicked(3)

let l3 = overListed(3)

let p1 = overPicked(0)

let count =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let sizes n =
    0
    |> loop(n)
    |> Ashes.Text.fromInt

Ashes.IO.print(t3(Unit) + " " + p3(Unit) + " " + l3(Unit) + " " + p1(Unit) + " " + Ashes.Text.fromInt(count) + " " + sizes(0) + "," + sizes(1) + "," + sizes(2) + "," + sizes(10000) + " " + usedThunk(0))
