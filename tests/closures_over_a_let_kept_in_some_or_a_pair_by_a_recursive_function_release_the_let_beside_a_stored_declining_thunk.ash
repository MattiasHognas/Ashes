// expect: s3,s2,s1,s3ps3,s2ps2,s1ps1,s3,s2,s1,s3w,s2w,s1w,s3,s2s2,s1,s1,s2,s3,s2s3,s3k,s3,s2k,s2,s1k,s1,s3s3o81 7020used!
// A value a let names is handed to a function returning a closure over it, and the closure is kept in
// Some(..) or a pair: per element of a list a recursive function builds, over a list, over another
// closure, twice in one closure, gathered by a loop, or replacing a loop's argument. The closures are
// called after other strings were built; short fresh lists a hundred times.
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

let mk (t: Str) =
    given (u: Unit) -> t

let mkList (ts: List(Str)) =
    given (u: Unit) ->
        match ts with
            | [] -> "-"
            | x :: _ -> x

let wrap (f: Unit -> Str) =
    given (u: Unit) -> f(u) + "w"

let two (a: Str) (b: Str) =
    given (u: Unit) -> a + b

let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive make (n: Int) =
    if n <= 0
    then []
    else str(n) :: make(n - 1)

let recursive somes (n: Int) =
    if n <= 0
    then []
    else
        (let t = str(n)
        in
            t
            |> mk
            |> Some) :: somes(n - 1)

let recursive pairs (n: Int) =
    if n <= 0
    then []
    else
        (let t = str(n)
        in
            (t + "p", t
            |> mk
            |> Some)) :: pairs(n - 1)

let recursive lists (n: Int) =
    if n <= 0
    then []
    else
        (let ts = make(n)
        in
            ts
            |> mkList
            |> Some) :: lists(n - 1)

let recursive wraps (n: Int) =
    if n <= 0
    then []
    else
        (let f =
            n
            |> str
            |> mk
        in
            f
            |> wrap
            |> Some) :: wraps(n - 1)

let recursive twice (n: Int) =
    if n <= 0
    then []
    else
        (let t = str(n)
        in
            let g = mk(t)
            in
                if n % 2 == 0
                then
                    t
                    |> two(t)
                    |> Some
                else Some(g)) :: twice(n - 1)

let recursive gather (n: Int) (acc: List(Maybe(Unit -> Str))) =
    if n <= 0
    then acc
    else
        let t = str(n)
        in
            gather(n - 1)(Some(mk(t)) :: acc)

let recursive latest (n: Int) (f: Maybe(Unit -> Str)) =
    if n <= 0
    then f
    else
        let t = str(n)
        in
            match f with
                | Some(g) ->
                    if n % 2 == 0
                    then
                        Unit
                        |> g
                        |> two(t)
                        |> Some
                        |> latest(n - 1)
                    else latest(n - 1)(f)
                | None ->
                    t
                    |> mk
                    |> Some
                    |> latest(n - 1)

let recursive walk (xs: List(Str)) =
    match xs with
        | [] -> []
        | x :: rest ->
            let t = x + "k"
            in
                (t
                |> mk
                |> Some, x
                |> mk
                |> Some) :: walk(rest)

let one (n: Int) =
    (let t = str(n)
    in (mk(t), t + "o"))

let recursive noise (n: Int) (acc: Str) =
    if n <= 0
    then Ashes.Text.length(acc)
    else noise(n - 1)(acc + str(n))

let recursive run (fs: List(Maybe(Unit -> Str))) (acc: Str) =
    match fs with
        | [] -> acc
        | Some(f) :: rest -> run(rest)(acc + f(Unit) + ",")
        | None :: rest -> run(rest)(acc + "-,")

let recursive runPairs (fs: List((Str, Maybe(Unit -> Str)))) (acc: Str) =
    match fs with
        | [] -> acc
        | (s, f) :: rest -> runPairs(rest)(acc + s + run([f])(""))

let recursive runBoth (fs: List((Maybe(Unit -> Str), Maybe(Unit -> Str)))) (acc: Str) =
    match fs with
        | [] -> acc
        | (f, g) :: rest -> runBoth(rest)(acc + run([f, g])(""))

let once (n: Int) =
    (let a = somes(n)
    in
        let b = pairs(n)
        in
            let c = lists(n)
            in
                let d = wraps(n)
                in
                    let e = twice(n)
                    in
                        let g = gather(n)([])
                        in
                            let h = latest(n)(None)
                            in
                                let w =
                                    n
                                    |> make
                                    |> walk
                                in
                                    let (o, p) = one(n)
                                    in
                                        let z = noise(30)("")
                                        in run(a)("") + runPairs(b)("") + run(c)("") + run(d)("") + run(e)("") + run(g)("") + run([h])("") + runBoth(w)("") + o(Unit) + p + Ashes.Text.fromInt(z))

let recursive lp (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        lp(i - 1)(acc + Ashes.Text.length(once(i % 5)))

Ashes.IO.print(once(3) + " " + Ashes.Text.fromInt(lp(100)(0)) + usedThunk(0))
