// expect: 01233 01233 123 123 01123 12393 1000 0,10,24,120000 3500
// A function hands a cell built from its let-bound list, in place, to a function returning a closure
// over it: a cons, two conses, a list literal, a constructor. The closure is returned inside a pair,
// a constructor or a list. The cell holds the list as it is, but the list was taken for unread and
// released when the function returned, so the closure walked freed cells. The closures are called
// after the function and after a thousand further allocations, in loops of zero, one, two and many
// iterations, and kept in a list by a loop.
type Box =
    | Box(List(Str), Int)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let textOf (xs: List(Str)) =
    given (u: Unit) -> joinAll("")(xs)

let ofBox (b: Box) =
    given (u: Unit) ->
        match b with
            | Box(xs, n) -> joinAll("")(xs) + Ashes.Text.fromInt(n)

let ofLists (ls: List(List(Str))) =
    given (u: Unit) ->
        match ls with
            | xs :: _ -> joinAll("")(xs)
            | [] -> "none"

let inPair (n: Int) =
    (let xs = build(n)([])
    in
        let r = textOf("0" :: xs)
        in (r, n))

let inSome (n: Int) =
    (let xs = build(n)([])
    in
        let r = textOf("0" :: "1" :: xs)
        in Some(r))

let inList (n: Int) =
    (let xs = build(n)([])
    in
        let r = ofLists([xs])
        in [r])

let boxed (n: Int) =
    (let xs = build(n)([])
    in
        let r =
            n + 6
            |> Box(xs)
            |> ofBox
        in (r, n))

let callPair p =
    match p with
        | (f, n) -> f(Unit) + Ashes.Text.fromInt(n)

let callSome o =
    match o with
        | Some(f) -> f(Unit)
        | None -> "none"

let callList fs =
    match fs with
        | f :: _ -> f(Unit)
        | [] -> "none"

let size (s: Str) = Ashes.Text.byteLength(s)

let recursive loop (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(acc + size(i % 4
        |> inPair
        |> callPair) + size(i % 4
        |> inSome
        |> callSome) + size(i % 4
        |> inList
        |> callList) + size(i % 4
        |> boxed
        |> callPair))

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else keep(i - 1)(inPair(i % 4) :: acc)

let recursive callAll ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest ->
            callAll(rest)(acc + size(callPair(p)))

let a = inPair(3)

let b = inSome(3)

let c = inList(3)

let d = boxed(3)

let many = keep(1000)([])

let count =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let sizes n =
    0
    |> loop(n)
    |> Ashes.Text.fromInt

Ashes.IO.print(callPair(a) + " " + callPair(a) + " " + callList(c) + " " + callList(c) + " " + callSome(b) + " " + callPair(d) + " " + Ashes.Text.fromInt(count) + " " + sizes(0) + "," + sizes(1) + "," + sizes(2) + "," + sizes(10000) + " " + Ashes.Text.fromInt(callAll(many)(0)))
