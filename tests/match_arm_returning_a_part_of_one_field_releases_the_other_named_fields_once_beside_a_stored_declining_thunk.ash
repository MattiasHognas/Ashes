// expect: p,,q;t1,,t1;t,,t1;t12345,12,t12345;t1234,12,t1234;p,,q;t12,,q;t1,1,t11;t,12,t;t12345,1,t;p,,q;t123,,1;t12,12,t12;t1,12,t1;t,,t1;used!
// An arm returns a value matched out of one field of a call's result, and names another field: a text, a
// list, or a closure. The result is released with all its fields, so the named one is not released again.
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
    else build(i - 1)(i :: acc)

let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let same x = x

let noise (k: Int) =
    []
    |> texts(k)
    |> joinAll("")
    |> Ashes.Text.length

let settle (k: Int) (s: Str) =
    if noise(k) < 0
    then "never"
    else s

let mk (n: Int) =
    (let xs = texts(n)([])
    in
        given (k: Int) -> joinAll("")(xs) + Ashes.Text.fromInt(k))

let addTo (xs: List(Str)) (k: Int) = joinAll("")(xs) + Ashes.Text.fromInt(k)

type Holder =
    | Pair(List(Str), Str)
    | Three(List(Str), List(Str), Str)
    | Closed(List(Str), Int -> Str)
    | Nested((Str, Int), List(Str))
    | Neither

let textOf (n: Int) =
    []
    |> texts(n % 6)
    |> joinAll("t")

let make (n: Int) =
    if n % 5 == 0
    then
        n + 1
        |> textOf
        |> Pair(textOf(n) :: texts(n % 4)([]))
    else
        if n % 5 == 1
        then
            n + 2
            |> textOf
            |> Three(textOf(n) :: texts(2)([]))(texts(n % 4)([]))
        else
            if n % 5 == 2
            then
                let s = textOf(n)
                in
                    Closed(s :: texts(n % 3)([]))(given (k: Int) -> s + Ashes.Text.fromInt(k))
            else
                if n % 5 == 3
                then
                    []
                    |> texts(n % 4)
                    |> Nested((textOf(n), n))
                else Neither

// Names the other fields and reads none of them.
let part (n: Int) =
    match make(n) with
        | Pair(x :: rest, s) -> x
        | Three(x :: rest, ys, s) -> x
        | Closed(x :: rest, f) -> x
        | Nested((x, k), ys) -> x
        | _ -> "p"

// Returns the rest of a list, with the other fields named.
let restOf (n: Int) =
    match make(n) with
        | Pair(x :: rest, s) -> rest
        | Three(x :: rest, ys, s) -> rest
        | Closed(x :: rest, f) -> rest
        | _ -> []

// Reads a named field before it returns the part, or returns the named field itself.
let readFirst (n: Int) =
    match make(n) with
        | Pair(x :: rest, s) ->
            if Ashes.Text.length(s) > 3
            then x
            else s
        | Three(x :: rest, ys, s) ->
            if joinAll("")(ys) == s
            then s
            else x
        | Closed(x :: rest, f) ->
            if Ashes.Text.length(f(n)) > 3
            then x
            else f(1)
        | Nested((x, k), y :: ys) ->
            if k > 5
            then x
            else y
        | _ -> "q"

let recursive all (i: Int) (acc: Str) =
    if i < 0
    then acc
    else
        all(i - 1)(acc + part(i) + "," + joinAll("")(restOf(i)) + "," + readFirst(i) + ";")

Ashes.IO.print(all(14)("") + usedThunk(0))
