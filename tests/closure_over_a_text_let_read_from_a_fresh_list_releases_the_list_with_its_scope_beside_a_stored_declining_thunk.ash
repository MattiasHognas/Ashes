// expect: none0 13 3000/3000 3 padded  13 2893 25429used!
// A function binds a text read out of a list or a string it built (a head, the rest after the first
// character, a trimmed text) and returns it, or a closure over it; the list and the string are released
// at the end of their scope, and the text is read after 1,000 further allocations.
// Beside a stored declining thunk.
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

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let headStr xs =
    match xs with
        | x :: _ -> x
        | [] -> "none"

// The rest of the first character: a view of the head's bytes until it is copied.
let restOf (s: Str) =
    match Ashes.Text.uncons(s) with
        | None -> "empty"
        | Some((c, tail)) -> tail

let viewed (n: Int) =
    (let xs = build(n)([])
    in
        let k = Ashes.Collection.List.length(xs)
        in
            let h = headStr(xs)
            in
                given (u: Unit) -> h + Ashes.Text.fromInt(k))

let tailed (n: Int) =
    (let s = "x" + Ashes.Text.fromInt(n * 1000)
    in
        let t = restOf(s)
        in
            given (u: Unit) -> t + "/" + t)

let trimmed (n: Int) =
    (let s = " " + Ashes.Text.fromInt(n) + " padded "
    in
        let t = Ashes.Text.trim(s)
        in t)

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let v = viewed(i % 4)
        in
            let t = tailed(i)
            in
                loop(i - 1)(acc + Ashes.Text.length(v(Unit)) + Ashes.Text.length(t(Unit)) + Ashes.Text.length(trimmed(i)))

let v0 = viewed(0)

let v3 = viewed(3)

let t3 = tailed(3)

let r3 = trimmed(3)

let count = noise(1000)

v0(Unit) + " " + v3(Unit) + " " + t3(Unit) + " " + r3 + " " + " " + v3(Unit) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(loop(1000)(0)) + usedThunk(0) |> Ashes.IO.print
