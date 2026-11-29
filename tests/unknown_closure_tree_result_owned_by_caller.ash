// expect: 5 -1 2 5 4 2
// A closure no label resolves (a function parameter, or a closure picked from two branches)
// returning a tree: the caller reads the closure's returns bit, takes a reference-counted tree
// over and copies an arena one, and releases what it owns once the tree is read.
type Tree =
    | Leaf
    | Node(Tree, Int, Tree)

let rootVal t =
    match t with
        | Leaf -> -1
        | Node(l, v, r) -> v

let apply f =
    5
    |> f
    |> rootVal

let shared =
    Node(Node(Leaf)(1)(Leaf))(2)(Leaf)

let fresh =
    given (n) -> Node(Leaf)(n)(Leaf)

let leafy =
    given (n) -> Leaf

let captured =
    given (n) -> shared

let wrapsCaptured =
    given (n) -> Node(shared)(n)(Leaf)

let pick flag =
    if flag
    then
        given (n) -> Node(Leaf)(n)(Leaf)
    else
        given (n) -> Leaf

let picked =
    4
    |> pick(true)
    |> rootVal

Ashes.IO.print(Ashes.Text.fromInt(apply(fresh)) + " " + Ashes.Text.fromInt(apply(leafy)) + " " + Ashes.Text.fromInt(apply(captured)) + " " + Ashes.Text.fromInt(apply(wrapsCaptured)) + " " + Ashes.Text.fromInt(picked) + " " + Ashes.Text.fromInt(rootVal(shared)))
