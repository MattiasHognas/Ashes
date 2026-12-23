// expect: h3,1234h4,12345h512345,12last12last,12k,123,123k,2341, 15775used!
// A function returns a constructor holding a list it built beside a closure, alone, over the list or over
// a name matched out of it, read after 1,000 further allocations. Where another constructor is returned,
// over a name matched out of the first, the list outlives the first.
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

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

type Pack =
    | Pack(List(Str), Unit -> Str)
    | Bare(Str)

let usePack (p: Pack) =
    match p with
        | Pack(xs, f) -> joinAll("")(xs) + f(Unit) + ","
        | Bare(s) -> s + ","

let overList (n: Int) =
    (let xs = build(n)([])
    in
        let h = "h" + Ashes.Text.fromInt(n)
        in
            if n % 3 == 0
            then Bare(h)
            else
                if n % 3 == 1
                then
                    Pack(xs)(given (u: Unit) -> h)
                else
                    Pack(xs)(given (u: Unit) -> h + joinAll("")(xs)))

let overHead (n: Int) =
    (let xs = build(n)("last" :: [])
    in
        match xs with
            | y :: rest ->
                Pack(xs)(given (u: Unit) -> y + joinAll("")(rest))
            | [] -> Bare("none"))

let matched (n: Int) =
    (let p =
        Pack(build(n)([]))(given (u: Unit) -> "k")
    in
        match p with
            | Pack(ys, f) ->
                if n % 2 == 0
                then p
                else
                    Pack([])(given (u: Unit) -> joinAll("")(ys))
            | Bare(s) -> Bare(s))

let tailOf (n: Int) =
    (let p =
        Pack(build(n + 1)([]))(given (u: Unit) -> "k")
    in
        match p with
            | Pack(y :: rest, f) ->
                if n % 2 == 0
                then p
                else
                    Pack(rest)(given (u: Unit) -> y)
            | _ -> p)

let recursive loop (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.length(usePack(overList(i % 6)) + usePack(overHead(i % 4)) + usePack(matched(i % 5)) + usePack(tailOf(i % 4))))

let l3 = overList(3)

let l4 = overList(4)

let l5 = overList(5)

let h2 = overHead(2)

let m2 = matched(2)

let m3 = matched(3)

let t2 = tailOf(2)

let t3 = tailOf(3)

let z = noise(1000)

usePack(l3) + usePack(l4) + usePack(l5) + usePack(h2) + usePack(m2) + usePack(m3) + usePack(t2) + usePack(t3) + " " + Ashes.Text.fromInt(z + loop(500)(0)) + usedThunk(0) |> Ashes.IO.print
