// expect: 171 231 282 231 171 231 191 171 171 372
// A function that calls one of two functions it cannot name (`if c then f(x) else g(x)`), one or
// returns its argument, a third by a match, and a loop whose exit makes the call. The result is a
// constructor, a recursive one, a pair, a list, a text or a function; the caller asks for what the
// called function owns, and is answered on whichever path ran.
type Box =
    | Box(Str)
    | Empty

type Tree =
    | Leaf(Str)
    | Node(Tree, Tree)

let boxOf n = Box("b" + Ashes.Text.fromInt(n))

let treeOf n = Node(Leaf("t" + Ashes.Text.fromInt(n)))(Leaf("u"))

let pairOf n = ("p" + Ashes.Text.fromInt(n), [Ashes.Text.fromInt(n)])

let listOf n = [Ashes.Text.fromInt(n), "x"]

let textOf n = "s" + Ashes.Text.fromInt(n)

let holdOf n =
    (let s = textOf(n)
    in
        given (k) -> s + Ashes.Text.fromInt(k))

let choose c f g x =
    if c
    then f(x)
    else g(x)

let orSelf c f x =
    if c
    then f(x)
    else x

let three n f g h x =
    match n % 3 with
        | 0 -> f(x)
        | 1 -> g(x)
        | _ ->
            let y = h(x)
            in y

let recursive until f n x =
    if n == 0
    then f(x)
    else
        if n == 1
        then until(f)(n - 1)(x)
        else until(f)(n - 1)(x)

let wrap b =
    match b with
        | Box(s) -> Box(s + "!")
        | Empty -> Box("e")

let box b =
    match b with
        | Box(s) -> s
        | Empty -> "."

let recursive tree t =
    match t with
        | Leaf(s) -> s
        | Node(l, r) -> tree(l) + tree(r)

let pair p =
    match p with
        | (s, xs) -> s + Ashes.Text.join(",")(xs)

let a v =
    v
    |> choose(v % 3 == 0)(boxOf)(boxOf)
    |> box

let b v =
    v
    |> choose(v % 3 == 0)(treeOf)(treeOf)
    |> tree

let c v =
    v
    |> choose(v % 3 == 0)(pairOf)(pairOf)
    |> pair

let d v =
    v
    |> choose(v % 3 == 0)(listOf)(listOf)
    |> Ashes.Text.join(",")

let e v = choose(v % 3 == 0)(textOf)(textOf)(v)

let f v = choose(v % 3 == 0)(holdOf)(holdOf)(v)(1)

let g v =
    v
    |> boxOf
    |> orSelf(v % 3 == 0)(wrap)
    |> box

let h v =
    v
    |> three(v)(boxOf)(boxOf)(boxOf)
    |> box

let i v =
    v
    |> until(boxOf)(v)
    |> box

let j v =
    (let kept = boxOf(v)
    in
        box(orSelf(v % 2 == 0)(wrap)(kept)) + box(kept))

let recursive total f n acc =
    if n == 0
    then acc
    else
        total(f)(n - 1)(acc + Ashes.Text.byteLength(f(n)))

[a, b, c, d, e, f, g, h, i, j]
|> Ashes.Collection.List.map(given (k) ->
    0
    |> total(k)(60)
    |> Ashes.Text.fromInt)
|> Ashes.Text.join(" ")
|> Ashes.IO.print
