// expect: n 123 k12 m23 1short12 1234 p12q12  123 18026used!
// A match arm binds its closure over parts of a fresh list, a pair with a closure or a string to a name
// and returns it, alone, from a branch, or after calling it; the caller applies it at once, binds it,
// or keeps it past 1,000 further allocations.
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

let useIt (n: Int) =
    match build(n)([]) with
        | c :: rest ->
            let k =
                given (u: Unit) -> joinAll(c)(rest)
            in k
        | [] ->
            given (u: Unit) -> "n"

let branched (n: Int) =
    match build(n)([]) with
        | c :: rest ->
            let k =
                given (u: Unit) -> joinAll("k" + c)(rest)
            in
                let m =
                    given (u: Unit) -> joinAll("m")(rest)
                in
                    if n % 2 == 0
                    then k
                    else m
        | [] ->
            given (u: Unit) -> "b"

let called (n: Int) =
    match build(n)([]) with
        | c :: rest ->
            let k =
                given (u: Unit) -> joinAll(c)(rest)
            in
                if Ashes.Text.length(k(Unit)) > 3
                then k
                else
                    given (u: Unit) -> c + "short" + k(Unit)
        | [] ->
            given (u: Unit) -> "c"

let pairOf (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("p")(xs), build(n)([]))

let fromPair (n: Int) =
    match pairOf(n) with
        | (f, xs) ->
            let k =
                given (u: Unit) -> f(Unit) + joinAll("q")(xs)
            in k

let size (f: Unit -> Str) =
    Unit
    |> f
    |> Ashes.Text.length

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let b = branched(i % 4)
        in
            loop(i - 1)(acc + Ashes.Text.length(useIt(i % 3)(Unit)) + Ashes.Text.length(b(Unit) + b(Unit)) + size(called(i % 5)) + Ashes.Text.length(fromPair(i % 3)(Unit)))

let u0 = useIt(0)

let u3 = useIt(3)

let b2 = branched(2)

let b3 = branched(3)

let c2 = called(2)

let c4 = called(4)

let p2 = fromPair(2)

let count = noise(1000)

u0(Unit) + " " + u3(Unit) + " " + b2(Unit) + " " + b3(Unit) + " " + c2(Unit) + " " + c4(Unit) + " " + p2(Unit) + " " + " " + u3(Unit) + " " + Ashes.Text.fromInt(count + loop(1000)(0)) + usedThunk(0) |> Ashes.IO.print
