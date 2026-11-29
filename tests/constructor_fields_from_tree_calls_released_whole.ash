// expect: 7 4 18 26 14 5
// A tree node whose child fields are fresh trees returned by calls is built on the
// reference-counted heap owning them, so the caller releases the whole tree, children included.
type Tree =
    | Leaf
    | Node(Tree, Int, Tree)

let recursive size t =
    match t with
        | Leaf -> 0
        | Node(l, v, r) -> 1 + size(l) + size(r)

let recursive total t =
    match t with
        | Leaf -> 0
        | Node(l, v, r) -> v + total(l) + total(r)

let mk n =
    Leaf
    |> Node(Leaf)(2)
    |> Node(Node(Leaf)(1)(Leaf))(n)

let deep n =
    n
    |> mk
    |> Node(mk(n))(n + 4)

let pick n =
    if n > 2
    then Leaf
    else
        Node(mk(n))(n)(Leaf)

let wrap n =
    n
    |> pick
    |> Node(deep(n))(0)

let viaLet n =
    (let a = mk(n)
    in Node(a)(1)(Leaf))

let twice =
    (let t = deep(3)
    in size(t) + total(t))

let kept = [deep(1), deep(2)]

let recursive sumAll ts =
    match ts with
        | [] -> 0
        | t :: rest -> size(t) + sumAll(rest)

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(1
|> deep
|> size) + " " + show(size(pick(1)) + size(pick(5))) + " " + show(1
|> wrap
|> total) + " " + show(twice) + " " + show(sumAll(kept)) + " " + show(size(viaLet(4)) + size(Node(mk(2))(0)(Leaf)) - 3))
