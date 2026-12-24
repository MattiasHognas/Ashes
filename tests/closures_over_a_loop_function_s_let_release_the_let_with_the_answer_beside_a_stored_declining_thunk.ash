// expect: L4321,L321,L21,L1,|L321/321,L21/21,L1/1,|L1,L21,L321,L4321,|L1|20|L321|L54321,L321,L1,|s8/s8/87654321,7/7/654321,-/s6/s6654321,L54321/s5/54321,s4/s4/4321,3/3/21,-/s2/s221,L1/s1/1,|7962used!
// A let a closure of the round's answer reads, in a function that calls itself: the let is handed on
// with the answer or released with it, whichever arm made the closure.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive make (n: Int) =
    if n <= 0
    then []
    else Ashes.Text.fromInt(n) :: make(n - 1)

let recursive names (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> names(rest)(acc + x)

let mk (t: Str) =
    given (u: Unit) -> t

let mkList (ts: List(Str)) =
    given (u: Unit) -> names(ts)("L")

type Holder =
    | Runs(Unit -> Str)
    | Nothing

let show (f: Maybe(Unit -> Str)) =
    match f with
        | Some(g) -> g(Unit)
        | None -> "-"

let recursive built (n: Int) =
    if n <= 0
    then []
    else
        (let ts = make(n)
        in
            ts
            |> mkList
            |> Some) :: built(n - 1)

let recursive paired (n: Int) =
    if n <= 0
    then []
    else
        (let ts = make(n)
        in (mkList(ts), ts)) :: paired(n - 1)

let recursive gathered (n: Int) (acc: List(Maybe(Unit -> Str))) =
    if n <= 0
    then acc
    else
        gathered(n - 1)((let ts = make(n)
        in
            ts
            |> mkList
            |> Some) :: acc)

let recursive latest (n: Int) (last: Maybe(Unit -> Str)) =
    if n <= 0
    then last
    else
        latest(n - 1)(let ts = make(n)
        in
            ts
            |> mkList
            |> Some)

let recursive measured (n: Int) (sum: Int) =
    if n <= 0
    then sum
    else
        let shown =
            let ts = make(n)
            in
                ts
                |> mkList
                |> Some
        in
            measured(n - 1)(sum + Ashes.Text.byteLength(show(shown)))

let recursive first (n: Int) =
    if n <= 0
    then None
    else
        let f =
            let ts = make(n)
            in
                ts
                |> mkList
                |> Some
        in
            if n == 3
            then f
            else first(n - 1)

let recursive mixed (n: Int) =
    if n <= 0
    then []
    else
        if n % 2 == 0
        then mixed(n - 1)
        else
            (let ts = make(n)
            in
                ts
                |> mkList
                |> Some) :: mixed(n - 1)

let recursive armed (n: Int) =
    if n <= 0
    then []
    else
        (let t = "s" + Ashes.Text.fromInt(n)
        in
            let ts = make(n)
            in
                match n % 4 with
                    | 0 ->
                        (t
                        |> mk
                        |> Some, t, ts)
                    | 1 ->
                        (ts
                        |> mkList
                        |> Some, t, ts)
                    | 2 -> (None, t, t :: ts)
                    | _ ->
                        match ts with
                            | x :: rest ->
                                (x
                                |> mk
                                |> Some, x, rest)
                            | [] ->
                                (ts
                                |> mkList
                                |> Some, t, ts)) :: armed(n - 1)

let recursive runArmed (xs: List((Maybe(Unit -> Str), Str, List(Str)))) (acc: Str) =
    match xs with
        | [] -> acc
        | (f, t, ts) :: rest -> runArmed(rest)(acc + show(f) + "/" + t + "/" + names(ts)("") + ",")

let recursive runAll (xs: List(Maybe(Unit -> Str))) (acc: Str) =
    match xs with
        | [] -> acc
        | f :: rest -> runAll(rest)(acc + show(f) + ",")

let recursive runPairs (xs: List((Unit -> Str, List(Str)))) (acc: Str) =
    match xs with
        | [] -> acc
        | (f, ts) :: rest -> runPairs(rest)(acc + f(Unit) + names(ts)("/") + ",")

let recursive many (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        many(i - 1)(acc + Ashes.Text.byteLength(runAll(built(i % 5))("") + runPairs(paired(i % 5))("") + runAll(gathered(i % 5)([]))("") + show(latest(i % 5)(None)) + show(first(i % 5)) + runAll(mixed(i % 5))("") + runArmed(armed(i % 9))("")))

Ashes.IO.print(runAll(built(4))("") + "|" + runPairs(paired(3))("") + "|" + runAll(gathered(4)([]))("") + "|" + show(latest(4)(None)) + "|" + Ashes.Text.fromInt(measured(5)(0)) + "|" + show(first(5)) + "|" + runAll(mixed(5))("") + "|" + runArmed(armed(8))("") + "|" + Ashes.Text.fromInt(many(100)(0)) + usedThunk(0))
