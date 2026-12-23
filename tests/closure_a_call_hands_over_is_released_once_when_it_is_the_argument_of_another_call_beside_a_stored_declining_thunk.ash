// expect: 1?.12a12b 1234! 123p9 7 12s 1?121212121212 3321 1-1,12-1,12-2,123-2,123-3,1234-3, 2893 1-1,12-1,12-2,123-2,123-3,1234-3,1234!
let thunk f x =
    given (_u) -> f(x)

// Kept in a list, so no counted value may hold a closure of its type.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(num(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (k: Str) -> joinAll("")(xs) + k)

let wrap (g: Str -> Str) =
    (let ys = build(2)([])
    in
        given (k: Str) -> g(k) + joinAll("")(ys))

// Never called: its callers ask for the owners behind the closures `mk` and `wrap` return.
let recursive wrapRec (i: Int) =
    if i <= 0
    then
        1
        |> mk
        |> wrap
    else
        i - 1
        |> wrapRec
        |> wrap

let recursive wrapLoop (i: Int) (f: Str -> Str) =
    if i <= 0
    then f
    else
        f
        |> wrap
        |> wrap
        |> wrapLoop(i - 1)

let use (g: Str -> Str) (k: Str) = g(k) + "."

let twice (g: Str -> Str) = g("a") + g("b")

let kept (g: Str -> Str) = Some(g)

let paired (g: Str -> Str) (n: Int) = (g, n)

let ignore (g: Str -> Str) (n: Int) = n + 1

let same (g: Str -> Str) = g

let readKept o (k: Str) =
    match o with
        | Some(f) -> f(k)
        | None -> "none"

let readPair p (k: Str) =
    match p with
        | (f, n) -> f(k) + num(n)

let recursive go (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        go(i - 1)(acc + Ashes.Text.byteLength(use(mk(i % 4))("?") + twice(mk(i % 3)) + readKept(2
        |> mk
        |> kept)("k") + readPair(paired(mk(i % 2))(i))("p") + same(mk(3))("s") + wrapLoop(i % 3)(mk(1))("w")) + ignore(mk(i % 5))(i))

let recursive hold (i: Int) acc =
    if i == 0
    then acc
    else
        hold(i - 1)(paired(mk(i))(i) :: paired(i + 1
        |> mk
        |> same)(i) :: acc)

let recursive total xs (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + readPair(x)("-") + ",")

let held = hold(3)([])

let keptOne =
    4
    |> mk
    |> kept

let after = noise(1000)

let show =
    use(mk(1))("?") + twice(mk(2)) + " " + readKept(keptOne)("!") + " " + readPair(paired(mk(3))(9))("p") + " " + num(ignore(mk(5))(6)) + " " + same(mk(2))("s") + " " + wrapLoop(3)(mk(1))("?")

Ashes.IO.print(show + " " + num(go(60)(0)) + " " + total(held)("") + " " + num(after) + " " + total(held)("") + readKept(keptOne)("!"))
