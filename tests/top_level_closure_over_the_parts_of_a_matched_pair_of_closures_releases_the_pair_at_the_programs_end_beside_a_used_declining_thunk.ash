// expect: used! 123/1234 12:1 none 1234|12 123/1234 12:1 9 123/1234123/1234 | 2893
// Top-level bindings match a pair of counted closures and give a closure over its parts, one part of
// it, or a closure over the closure bound before. The pair was kept for the closure and never
// released. The closures are called before and after a thousand further allocations, the same pair is
// matched twice, one match takes the arm that reads no part, and a loop calls a kept closure and
// keeps closures over it in a list. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let pairOf (a: Int) (b: Int) = (mk(a), mk(b))

let maybePair (n: Int) =
    if n > 0
    then Some((mk(n), n - 1))
    else None

let pair = pairOf(3)(4)

let kept =
    match pair with
        | (x, y) ->
            given (u: Unit) -> x(u) + "/" + y(u)

let again =
    match pair with
        | (_, y) ->
            given (u: Unit) -> y(u) + "|"

let first = maybePair(2)

let held =
    match first with
        | Some((f, n)) ->
            given (u: Unit) -> f(u) + ":" + Ashes.Text.fromInt(n)
        | None ->
            given (u: Unit) -> "none"

let second = maybePair(0)

let missing =
    match second with
        | Some((f, _)) ->
            given (u: Unit) -> f(u)
        | None ->
            given (u: Unit) -> "none"

let over =
    given (u: Unit) -> kept(u) + kept(u)

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else
        keep(i - 1)((given (u: Unit) -> kept(u) + Ashes.Text.fromInt(i)) :: acc)

let recursive size fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            size(rest)(acc + Ashes.Text.byteLength(f(Unit)))

let before = kept(Unit) + " " + held(Unit) + " " + missing(Unit) + " " + again(Unit)

let many = keep(9)([])

let count =
    []
    |> build(1000)
    |> joinAll("")
    |> Ashes.Text.byteLength

Ashes.IO.print(usedThunk(0) + " " + before + mk(2)(Unit) + " " + kept(Unit) + " " + held(Unit) + " " + Ashes.Text.fromInt(size(many)(0) / 9) + " " + over(Unit) + " | " + Ashes.Text.fromInt(count))
