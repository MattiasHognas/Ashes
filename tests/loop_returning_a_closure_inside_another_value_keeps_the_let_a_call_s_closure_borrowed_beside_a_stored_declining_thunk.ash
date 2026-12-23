// A loop hands on, inside another value, a closure a call built over a `let` of the round:
// `latest(n - 1)(Some(two(t)(g(Unit))))`, and the same in a tuple, a record and a constructor. The
// closure stays in the arena beside the stored thunk and borrows the `let`, and the loop returns the
// value as it is. The reference parked for the `let` was released at the loop's return all the same,
// so the caller read a freed text. The loops run 0 to 4 rounds, and 100,000 where the closure is
// built over a helper's result; every result is read after 1,000 further allocations.
// expect: s6,s7,s2/2,s2/2,s2/4|s8-0,s9-0,s2/1-1,s2/1-1,s2/1-50000|s8-0,s9-0,s2/1-1,s2/1-1,s2/1-50000|s8,s9,s2/3,s2/3,s2/4|-,h2n,h1n,h13,h13|1940 used!
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let mk (t: Str) =
    given (u: Unit) -> t

let two (a: Str) (b: Str) =
    given (u: Unit) ->
        a + "/" + Ashes.Text.fromInt(Ashes.Text.length(b))

let twoList (a: List(Str)) (b: Str) =
    given (u: Unit) ->
        match a with
            | x :: _ -> x + b
            | [] -> b

let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let via (g: Unit -> Str) =
    Unit
    |> g
    |> Ashes.Text.length
    |> Ashes.Text.fromInt

let recursive make (n: Int) =
    if n <= 0
    then []
    else "h" + Ashes.Text.fromInt(n) :: make(n - 1)

let recursive noise (i: Int) (acc: List(Str)) =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

type Box =
    | Box(Unit -> Str)

type Held =
    | count: Int
    | get: Unit -> Str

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

let recursive inTuple (n: Int) (f: (Int, Unit -> Str)) =
    if n <= 0
    then f
    else
        let t = str(n)
        in
            match f with
                | (k, g) ->
                    if n % 2 == 0
                    then
                        inTuple(n - 1)((k + 1, g
                        |> via
                        |> two(t)))
                    else inTuple(n - 1)(f)

let recursive inRecord (n: Int) (f: Held) =
    if n <= 0
    then f
    else
        let t = str(n)
        in
            if n % 2 == 0
            then
                inRecord(n - 1)(Held(count = f.count + 1, get = f.get
                |> via
                |> two(t)))
            else inRecord(n - 1)(f)

let recursive inBox (n: Int) (f: Box) =
    if n <= 0
    then f
    else
        let t = str(n)
        in
            match f with
                | Box(g) ->
                    if n % 2 == 0
                    then
                        Unit
                        |> g
                        |> two(t)
                        |> Box
                        |> inBox(n - 1)
                    else inBox(n - 1)(f)

let recursive overList (n: Int) (f: Maybe(Unit -> Str)) =
    if n <= 0
    then f
    else
        let ts = make(n % 2 + 1)
        in
            match f with
                | Some(g) ->
                    if n % 2 == 0
                    then
                        g
                        |> via
                        |> twoList(ts)
                        |> Some
                        |> overList(n - 1)
                    else overList(n - 1)(f)
                | None ->
                    "n"
                    |> twoList(ts)
                    |> Some
                    |> overList(n - 1)

let read (f: Maybe(Unit -> Str)) =
    match f with
        | Some(g) -> g(Unit)
        | None -> "-"

let onceLatest (n: Int) =
    (let kept =
        n + 6
        |> str
        |> mk
        |> Some
        |> latest(n)
    in
        let count = noise(1000)([])
        in
            if count == 1000
            then read(kept)
            else "?")

let onceTuple (n: Int) =
    (let kept =
        inTuple(n)((0, n + 8
        |> str
        |> mk))
    in
        let count = noise(1000)([])
        in
            match kept with
                | (k, g) ->
                    if count == 1000
                    then g(Unit) + "-" + Ashes.Text.fromInt(k)
                    else "?")

let onceRecord (n: Int) =
    (let kept =
        inRecord(n)(Held(count = 0, get = n + 8
        |> str
        |> mk))
    in
        let count = noise(1000)([])
        in
            if count == 1000
            then kept.get(Unit) + "-" + Ashes.Text.fromInt(kept.count)
            else "?")

let onceBox (n: Int) =
    (let kept =
        n + 8
        |> str
        |> mk
        |> Box
        |> inBox(n)
    in
        let count = noise(1000)([])
        in
            match kept with
                | Box(g) ->
                    if count == 1000
                    then g(Unit)
                    else "?")

let onceList (n: Int) =
    (let kept = overList(n)(None)
    in
        let count = noise(1000)([])
        in
            if count == 1000
            then read(kept)
            else "?")

let row (once: Int -> Str) (last: Int) = once(0) + "," + once(1) + "," + once(2) + "," + once(3) + "," + once(last)

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.length(onceLatest(i % 5)) + Ashes.Text.length(onceTuple(i % 5)) + Ashes.Text.length(onceRecord(i % 5)) + Ashes.Text.length(onceBox(i % 5)) + Ashes.Text.length(onceList(i % 5)))

Ashes.IO.print(row(onceLatest)(4) + "|" + row(onceTuple)(100000) + "|" + row(onceRecord)(100000) + "|" + row(onceBox)(4) + "|" + row(onceList)(100000) + "|" + Ashes.Text.fromInt(rounds(100)(0)) + " " + usedThunk(0))
