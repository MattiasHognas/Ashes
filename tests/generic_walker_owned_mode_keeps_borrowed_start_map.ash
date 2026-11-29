// The owned mode on a borrowed starting map that is used again after the walk: the caller hands
// the walker a reference of its own, so the start map survives and folds to its own total.
// expect: 602015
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

let m0 =
    Ashes.Collection.Map.empty
    |> Ashes.Collection.Map.setInt(1001)(8)
    |> Ashes.Collection.Map.setInt(1000)(7)

let final =
    200
    |> grow
    |> walk(step)(m0)

let finalTotal =
    final |> Ashes.Collection.Map.foldLeft(given (t) ->
        given (_k) ->
            given (v) -> t + v)(0)

let startTotal =
    m0 |> Ashes.Collection.Map.foldLeft(given (t) ->
        given (_k) ->
            given (v) -> t + v)(0)

finalTotal * 1000 + startTotal
|> Ashes.Text.fromInt
|> Ashes.IO.print
