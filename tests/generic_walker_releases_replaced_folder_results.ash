// A user-written generic tree walker with a curried folder: the owned mode reaches the walker's
// self calls, and the folder's final stage releases each map it replaced.
// expect: 587
import Ashes.Collection.Map.MapTree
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

let recursive walk folder acc tree =
    match tree with
        | Leaf -> acc
        | Branch(left, key, right) ->
            let afterLeft = walk(folder)(acc)(left)
            in
                let afterNode = folder(afterLeft)(key)
                in walk(folder)(afterNode)(right)

let step (acc: MapTree(Int, Int)) (key: Int) = Ashes.Collection.Map.setInt(key)(key)(acc)

let final =
    200
    |> grow
    |> walk(step)(Ashes.Collection.Map.empty)

final
|> Ashes.Collection.Map.foldLeft(given (t) ->
    given (_k) ->
        given (v) -> t + v)(0)
|> Ashes.Text.fromInt
|> Ashes.IO.print
