// expect: used!; ; ; ; ; ; -//a,s1/n/a,; -/-/a,s3/-/a, | s1/s1/s1s1,; s1/k/s1,; s1/s1/a,s1/b/s1,; -/b/s1,; s1/s1/a,; s1/z/y,; s1/n/a,s1/s2/a,; -/-/a,s3/-/a, | s3/s3/s3s3,s2/s2/s2s2,s1/s1/s1s1,; s3/k/s3s2s1,s2/k/s2s1,s1/k/s1,; s3/s3/a,s3/b/s3,s2/s2/a,s2/b/s2,s1/s1/a,s1/b/s1,; -/b/s3,s2/s2/a,-/b/s1,; s3/s3/a,s2/s2/a,s1/s1/a,; s1/z/y,s2/z/y,s3/z/y,; s1/s2/a,s1/s2/a,; s3/-/a,s3/s6/a, | 4773
// A call answers a closure over a cell that names a let's text (`let o = Some(t) in mkSome(o)`), and
// the closure goes into a tuple of a list: consed onto a recursive call's list, made by a function of
// its own, on one arm only, stored twice, or as the last cell; or onto a loop's accumulator, or into
// a loop's parameters, handed on, exchanged, or called on the next round. The lists are read twice,
// with allocations in between. Beside a declining thunk that data keeps.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Rec =
    | run: Unit -> Str
    | text: Str
    | list: List(Str)

let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive make (n: Int) =
    if n <= 0
    then []
    else str(n) :: make(n - 1)

let recursive names (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> names(rest)(acc + x)

let mk (t: Str) =
    given (u: Unit) -> t

let mkList (ts: List(Str)) =
    given (u: Unit) -> names(ts)("L")

let mkPair (p: (Str, List(Str))) =
    given (u: Unit) ->
        match p with
            | (t, ts) -> names(ts)(t)

let mkSome (o: Maybe(Str)) =
    given (u: Unit) ->
        match o with
            | Some(t) -> t
            | None -> "none"

let recursive noise (n: Int) (acc: Str) =
    if n <= 0
    then Ashes.Text.length(acc)
    else noise(n - 1)(acc + str(n))

let show (f: Maybe(Unit -> Str)) =
    match f with
        | Some(g) -> g(Unit)
        | None -> "-"

let recursive onList (n: Int) =
    if n <= 0
    then []
    else
        let t = str(n)
        in
            let ts = make(2)
            in
                let o = Some(t)
                in
                    (o
                    |> mkSome
                    |> Some, match o with
                        | Some(x) -> x
                        | None -> "", [t, t]) :: onList(n - 1)

let cell (n: Int) =
    (let t = str(n)
    in
        let o = Some(t)
        in
            (o
            |> mkSome
            |> Some, "k", make(n)))

let recursive byFunction (n: Int) =
    if n <= 0
    then []
    else cell(n) :: byFunction(n - 1)

let recursive twice (n: Int) =
    if n <= 0
    then []
    else
        let t = str(n)
        in
            let o = Some(t)
            in
                (o
                |> mkSome
                |> Some, t, ["a"]) :: (o
                |> mkSome
                |> Some, "b", [t]) :: twice(n - 1)

let recursive onOneArm (n: Int) =
    if n <= 0
    then []
    else
        let t = str(n)
        in
            let o = Some(t)
            in
                if n % 2 == 0
                then
                    (o
                    |> mkSome
                    |> Some, t, ["a"]) :: onOneArm(n - 1)
                else (None, "b", [t]) :: onOneArm(n - 1)

let recursive last (n: Int) =
    if n <= 0
    then []
    else
        let t = str(n)
        in
            let o = Some(t)
            in
                let c =
                    (o
                    |> mkSome
                    |> Some, t, ["a"])
                in
                    if n == 7
                    then [c]
                    else c :: last(n - 1)

let recursive accumulated (n: Int) acc =
    if n <= 0
    then acc
    else
        let t = str(n)
        in
            let o = Some(t)
            in
                accumulated(n - 1)((o
                |> mkSome
                |> Some, "z", ["y"]) :: acc)

let recursive called (n: Int) (last: Maybe(Unit -> Str)) (acc: Str) =
    if n <= 0
    then (last, acc, ["a"])
    else
        let t = str(n)
        in
            let o = Some(t)
            in
                called(n - 1)(o
                |> mkSome
                |> Some)(match last with
                    | Some(g) -> g(Unit)
                    | None -> "n")

let recursive exchanged (n: Int) (last: Maybe(Unit -> Str)) (old: Maybe(Unit -> Str)) =
    if n <= 0
    then (last, show(old), ["a"])
    else
        let t = str(n)
        in
            let o = Some(t)
            in
                if n % 3 == 0
                then
                    exchanged(n - 1)(o
                    |> mkSome
                    |> Some)(last)
                else exchanged(n - 1)(old)(last)

let recursive run (xs: List((Maybe(Unit -> Str), Str, List(Str)))) (acc: Str) =
    match xs with
        | [] -> acc
        | (f, t, ts) :: rest -> run(rest)(acc + show(f) + "/" + t + "/" + names(ts)("") + ",")

let used xs =
    (let a = run(xs)("")
    in
        let k = noise(20)("")
        in
            let b = run(xs)("")
            in
                if a == b
                then a
                else a + "<>" + b + Ashes.Text.fromInt(k))

let once (n: Int) =
    Ashes.Text.join("; ")([n
    |> onList
    |> used, n
    |> byFunction
    |> used, n
    |> twice
    |> used, n
    |> onOneArm
    |> used, n
    |> last
    |> used, []
    |> accumulated(n)
    |> used, used([called(n)(None)(""), called(n + 1)(None)("")]), used([exchanged(n)(None)(None), exchanged(n + 3)(None)(None)])])

let long = once(40)

Ashes.IO.print(usedThunk(0) + once(0) + " | " + once(1) + " | " + once(3) + " | " + Ashes.Text.fromInt(Ashes.Text.byteLength(long)))
