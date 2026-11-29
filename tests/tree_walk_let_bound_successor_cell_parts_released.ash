// expect: 3
// A tree walk's successor cell is bound by a `let` and its head is a cell consed onto the node's
// list (`let afterNode = (key :: value) :: afterLeft in walk(afterNode)(right)`). The back edge
// copies the arena cell, inner cell included, as it copies one written in the argument, so the
// references the two cells took of the node's list and of the left walk's result are released after
// the copy. Kept by the arena cells, they were never released.
type Tree =
    | Leaf
    | Branch(Tree, Int, List(Int), Tree)

let recursive copyInto (acc: List(List(Int))) (tree: Tree) =
    match tree with
        | Leaf -> acc
        | Branch(left, key, value, right) ->
            let afterLeft = copyInto(acc)(left)
            in
                let afterNode = (key :: value) :: afterLeft
                in copyInto(afterNode)(right)

let tree =
    Leaf
    |> Branch(Leaf)(3)([6])
    |> Branch(Branch(Leaf)(2)([5])(Leaf))(1)([3, 4])

tree
|> copyInto([])
|> Ashes.Collection.List.length
|> Ashes.IO.print
