// expect: 1z2 1 2! 1w2d 1z2,2,2,2!,2,2893 682282 72500used!
// Closures over the rest of a caller's 20,000 element list, matched from a call: a literal beside a
// call, a call beside a literal, a literal over values its arm binds, or one captured by the closure
// the function returns. Each refers to the rest, so a step of the loop costs the same however long
// the list is. The same over fresh lists the match releases, with a caller that does not ask for a
// counted closure, read after 1,000 further allocations.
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

let hold (xs: List(Str)) = xs

let first f =
    Unit
    |> f
    |> Ashes.Text.length

let headOr (x: Str) (rest: List(Str)) =
    match rest with
        | [] -> x
        | y :: _ -> y

let mkc (x: Str) (rest: List(Str)) =
    given (u: Unit) -> headOr(x)(rest)

let dflt (s: Str) =
    given (u: Unit) -> s

let litcall (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            given (u: Unit) -> headOr(x)(rest)
        | [] -> dflt("e")

let callboth (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            if Ashes.Text.length(x) > 2
            then mkc(x)(rest)
            else
                given (u: Unit) -> headOr(x)(rest)
        | [] -> dflt("e")

let letstr (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            let y = x + "z"
            in
                given (u: Unit) -> y + headOr(x)(rest)
        | [] ->
            given (u: Unit) -> "e"

let letint (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            let y = Ashes.Text.length(x)
            in
                given (u: Unit) -> headOr(x)(rest) + Ashes.Text.fromInt(y)
        | [] ->
            given (u: Unit) -> "e"

let letpart (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            let y = rest
            in
                given (u: Unit) -> headOr(x)(y)
        | [] ->
            given (u: Unit) -> "e"

let captured (xs: List(Str)) =
    (let f =
        match hold(xs) with
            | x :: rest ->
                given (u: Unit) -> headOr(x)(rest)
            | [] ->
                given (u: Unit) -> "e"
    in
        given (u: Unit) -> f(u) + "!")

let overClosure (g: Str -> Str) (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            let y = x + "w"
            in
                given (u: Unit) -> g(y + headOr(x)(rest))
        | [] -> dflt("e")

let recursive litcallwalk (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest ->
            litcallwalk(rest)(acc + first(litcall(xs)))

let recursive callbothwalk (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest ->
            callbothwalk(rest)(acc + first(callboth(xs)))

let recursive letstrwalk (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest ->
            letstrwalk(rest)(acc + first(letstr(xs)))

let recursive letintwalk (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest ->
            letintwalk(rest)(acc + first(letint(xs)))

let recursive letpartwalk (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest ->
            letpartwalk(rest)(acc + first(letpart(xs)))

let recursive capturedwalk (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest ->
            capturedwalk(rest)(acc + first(captured(xs)))

let big = build(20000)([])

let sum = litcallwalk(big)(0) + callbothwalk(big)(0) + letstrwalk(big)(0) + letintwalk(big)(0) + letpartwalk(big)(0) + capturedwalk(big)(0)

let fresh (n: Int) = build(n)([Ashes.Text.fromInt(n) + "th"])

let inList (xs: List(Str)) = [letstr(xs), callboth(xs), litcall(xs), captured(xs), letpart(xs)]

let recursive runAll (fs: List(Unit -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> runAll(rest)(acc + f(Unit) + ",")

let a =
    3
    |> fresh
    |> letstr

let b = callboth("long" :: fresh(3))

let c =
    4
    |> fresh
    |> captured

let d =
    5
    |> fresh
    |> overClosure(given (s: Str) -> s + "d")

let count = noise(1000)

let recursive many (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        many(i - 1)(acc + first(i % 4
        |> fresh
        |> letstr) + first(callboth("long" :: fresh(i % 4))) + first(i % 4
        |> fresh
        |> captured) + first(i % 4
        |> fresh
        |> overClosure(given (s: Str) -> s + "d")))

a(Unit) + " " + b(Unit) + " " + c(Unit) + " " + d(Unit) + " " + runAll(2
|> fresh
|> inList)("") + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(sum) + " " + Ashes.Text.fromInt(many(5000)(0)) + usedThunk(0) |> Ashes.IO.print
