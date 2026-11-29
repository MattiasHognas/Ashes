// A generic walker whose folder conses onto a list: the folder's stage does not take a list over,
// so the caller keeps the borrowed protocol.
// expect: 200
type Tree =
    | Leaf
    | Branch(Tree, Int, Tree)

let recursive grow n =
    match n with
        | 0 -> Leaf
        | _ ->
            (n - 1) / 2
            |> grow
            |> Branch(grow(n / 2))(n)

let foldTree folder state =
    (let recursive go acc tree =
        match tree with
            | Leaf -> acc
            | Branch(left, key, right) ->
                let afterLeft = go(acc)(left)
                in
                    let afterNode = folder(afterLeft)(key)
                    in go(afterNode)(right)
    in go(state))

let step (acc: List(Int)) (key: Int) = key :: acc

let final =
    200
    |> grow
    |> foldTree(step)([])

final
|> Ashes.Collection.List.length
|> Ashes.Text.fromInt
|> Ashes.IO.print
