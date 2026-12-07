// expect: 3 107
import Ashes.Collection.Map.MapTree
let edgesAt (index: Int) (edges: MapTree(Int, List(Int))) =
    match Ashes.Collection.Map.getInt(index)(edges) with
        | Some(blocks) -> blocks
        | None -> []

let recursive collect (children: MapTree(Int, List(Int))) (roots: List(Int)) (pending: List(List(Int))) =
    match roots with
        | [] -> pending
        | root :: rest -> collect(children)(rest)([edgesAt(root)(children)])

let recursive sumAll (xs: List(List(Int))) (acc: Int) =
    match xs with
        | [] -> acc
        | (y :: ys) :: rest -> sumAll(ys :: rest)(acc + y)
        | [] :: rest -> sumAll(rest)(acc)

let recursive churn (i: Int) (acc: List(Str)) =
    if i == 0
    then Ashes.Collection.List.length(acc)
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let kept =
    (let children =
        Ashes.Collection.Map.empty
        |> Ashes.Collection.Map.setInt(0)([1, 2])
        |> Ashes.Collection.Map.setInt(1)([3, 100 + 4])
    in collect(children)([0, 1])([]))

let spent = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(spent / 1000 + 2) + " " + Ashes.Text.fromInt(sumAll(kept)(0)))
