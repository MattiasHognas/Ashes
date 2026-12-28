// expect: 1233 12344c123443 1233 none 11 1233 1000 0,16,39,200000 8832 used!
// A function returns a closure over a fresh list inside a constructor: `Some`, one of its
// own with a second field, one on a single branch, one inside a pair, and one written around the
// call with no let. The arena constructor releases nothing, so the list the closure had captured
// was left behind at every call. The closure is built over an arena copy. Loops of zero, one, two
// and many iterations call the closures at once, a loop keeps the constructors in a list, and all
// are read after a thousand further allocations. Beside a stored declining thunk.
type Held =
    | Held(Unit -> Str, Int)
    | Empty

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

let countOf xs =
    given (u: Unit) ->
        joinAll("")(xs) + Ashes.Text.fromInt(Ashes.Collection.List.length(xs))

let some (n: Int) =
    (let r =
        []
        |> build(n)
        |> countOf
    in Some(r))

let held (n: Int) =
    (let xs = build(n + 1)([])
    in
        let r = countOf(xs)
        in Held(r)(n))

let branch (n: Int) =
    (let r =
        []
        |> build(n)
        |> countOf
    in
        if n % 2 == 0
        then None
        else Some(r))

let inPair (n: Int) =
    (let r =
        []
        |> build(n)
        |> countOf
    in (Some(r), n))

let direct (n: Int) =
    []
    |> build(n)
    |> countOf
    |> Some

let call o =
    match o with
        | Some(f) -> f(Unit)
        | None -> "none"

let callHeld h =
    match h with
        | Held(f, n) -> f(Unit) + "c" + f(Unit) + Ashes.Text.fromInt(n)
        | Empty -> "empty"

let callPair p =
    match p with
        | (o, _) -> call(o)

let size (s: Str) = Ashes.Text.byteLength(s)

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + size(i % 4
        |> some
        |> call) + size(i % 4
        |> held
        |> callHeld) + size(i % 4
        |> branch
        |> call) + size(i % 4
        |> inPair
        |> callPair) + size(i % 4
        |> direct
        |> call))

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else keep(i - 1)(some(i % 4) :: branch(i % 3) :: direct(i % 5) :: acc)

let recursive callAll fs (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> callAll(rest)(acc + call(f))

let a = some(3)

let b = held(3)

let c = branch(3)

let d = branch(2)

let e = inPair(1)

let f = direct(3)

let many = keep(1000)([])

let count =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let sizes n =
    0
    |> loop(n)
    |> Ashes.Text.fromInt

Ashes.IO.print(call(a) + " " + callHeld(b) + " " + call(c) + " " + call(d) + " " + callPair(e) + " " + call(f) + " " + Ashes.Text.fromInt(count) + " " + sizes(0) + "," + sizes(1) + "," + sizes(2) + "," + sizes(10000) + " " + Ashes.Text.fromInt(""
|> callAll(many)
|> size) + " " + usedThunk(0))
