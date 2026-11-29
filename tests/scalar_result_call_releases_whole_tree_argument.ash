// expect: 5 3 2
// A fresh tree handed to a function returning an integer is released whole after the call: the
// integer result cannot hold any part of the tree, so the inner nodes go with the root.
type Tree =
    | Leaf
    | Node(Tree, Int, Tree)

let rootVal t =
    match t with
        | Leaf -> -1
        | Node(l, v, r) -> v

let recursive size t =
    match t with
        | Leaf -> 0
        | Node(l, v, r) -> 1 + size(l) + size(r)

let mk n =
    Leaf
    |> Node(Leaf)(2)
    |> Node(Node(Leaf)(1)(Leaf))(n)

let first =
    5
    |> mk
    |> rootVal

let count =
    1
    |> mk
    |> size

let leafy =
    Leaf
    |> Node(Leaf)(2)
    |> rootVal

Ashes.IO.print(Ashes.Text.fromInt(first) + " " + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(leafy))
