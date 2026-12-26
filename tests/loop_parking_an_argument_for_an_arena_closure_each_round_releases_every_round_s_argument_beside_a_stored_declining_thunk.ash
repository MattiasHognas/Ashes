// A loop hands a call a value its closure keeps, every round: `gather(n - 1)(Some(mk(t)) :: acc)`
// and `latest(n - 1)(Some(two(t)(g(Unit))))`. Beside the stored thunk the closure stays in the
// arena and borrows the value, whose reference waits in a slot of the loop; the round after moved
// it to a second slot, and the third round stored that slot again over it: all but the last two
// rounds' values were left to nobody. Each loop runs 0, 1, 2, 3 and 100,000 rounds, and every
// result is read after 1,000 further allocations.
// expect: |s1,|s1,s2,|s1,s2,s3,|589895|-|s1|s2|s2/2|s2/4|1189 used!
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

let str (n: Int) = "s" + Ashes.Text.fromInt(n)

let recursive noise (i: Int) (acc: List(Str)) =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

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

let read (f: Maybe(Unit -> Str)) =
    match f with
        | Some(g) -> g(Unit)
        | None -> "-"

let recursive run (fs: List(Maybe(Unit -> Str))) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> run(rest)(acc + read(f) + ",")

let recursive lengths (fs: List(Maybe(Unit -> Str))) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            lengths(rest)(acc + Ashes.Text.length(read(f)))

let onceGather (n: Int) =
    (let kept = gather(n)([])
    in
        let count = noise(1000)([])
        in
            if count == 1000
            then run(kept)("")
            else "?")

let largeGather (n: Int) =
    (let kept = gather(n)([])
    in
        let count = noise(1000)([])
        in
            count
            |> lengths(kept)
            |> Ashes.Text.fromInt)

let onceLatest (n: Int) =
    (let kept = latest(n)(None)
    in
        let count = noise(1000)([])
        in
            if count == 1000
            then read(kept)
            else "?")

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        rounds(i - 1)(acc + Ashes.Text.length(onceGather(i % 7)) + Ashes.Text.length(onceLatest(i % 7)))

Ashes.IO.print(onceGather(0) + "|" + onceGather(1) + "|" + onceGather(2) + "|" + onceGather(3) + "|" + largeGather(100000) + "|" + onceLatest(0) + "|" + onceLatest(1) + "|" + onceLatest(2) + "|" + onceLatest(3) + "|" + onceLatest(100000) + "|" + Ashes.Text.fromInt(rounds(100)(0)) + " " + usedThunk(0))
