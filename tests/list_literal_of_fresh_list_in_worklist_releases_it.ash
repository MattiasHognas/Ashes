// expect: 20
import Ashes.Collection.Map.MapTree
let edgesAt (index: Int) (edges: MapTree(Int, List(Int))) =
    match Ashes.Collection.Map.getInt(index)(edges) with
        | Some(blocks) -> blocks
        | None -> []

let recursive walk (children: MapTree(Int, List(Int))) (roots: List(Int)) (open: List(Int)) (pending: List(List(Int))) (clock: Int) =
    match (open, pending) with
        | (block :: openRest, [] :: pendingRest) -> walk(children)(roots)(openRest)(pendingRest)(clock + 1)
        | (block :: openRest, (child :: more) :: pendingRest) -> walk(children)(roots)(child :: block :: openRest)(edgesAt(child)(children) :: more :: pendingRest)(clock + 1)
        | _ ->
            match roots with
                | [] -> clock
                | root :: rest -> walk(children)(rest)([root])([edgesAt(root)(children)])(clock + 1)

let one (u: Int) =
    (let children =
        Ashes.Collection.Map.empty
        |> Ashes.Collection.Map.setInt(0)([1, 2])
        |> Ashes.Collection.Map.setInt(1)([3, u - u + 4])
    in walk(children)([0])([])([])(0) - 6)

let recursive go (i: Int) (n: Int) =
    if i == 0
    then n
    else go(i - 1)(n + one(i))

0
|> go(5)
|> Ashes.IO.print
