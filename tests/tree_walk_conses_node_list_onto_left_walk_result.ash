// expect: 3
// A non-tail tree walk threads a list of lists: each node conses the list it holds onto the list
// the left walk returned (`walk(value :: walk(acc)(left))(right)`, the inner call bound by a
// `let`). The edge refills the list with a call's result and pushes a cell onto it, so a list of
// lists of scalars is placed on the reference-counted heap and its back edge releases each
// predecessor. Left in the arena, the cell kept a reference to every node's list that nothing
// released.
type Tree =
    | Leaf
    | Branch(Tree, Int, List(Int), Tree)

let recursive copyInto (acc: List(List(Int))) (tree: Tree) =
    match tree with
        | Leaf -> acc
        | Branch(left, key, value, right) ->
            let afterLeft = copyInto(acc)(left)
            in copyInto(value :: afterLeft)(right)

let tree =
    Leaf
    |> Branch(Leaf)(3)([6])
    |> Branch(Branch(Leaf)(2)([5])(Leaf))(1)([3, 4])

tree
|> copyInto([])
|> Ashes.Collection.List.length
|> Ashes.IO.print
