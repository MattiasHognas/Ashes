// expect: 12000
// A tail-modulo-cons rebuild conses onto an inner list matched out of a tuple scrutinee: the cell
// takes one reference to that list, the pattern owner's duplicate, and no second retain, so each
// round's lists are released.
let recursive recordCall (arguments: List(Int)) (flow: List(List(Int))) =
    match (arguments, flow) with
        | (argument :: restArguments, sources :: restFlow) -> (argument :: sources) :: recordCall(restArguments)(restFlow)
        | _ -> flow

let recursive countNodes (nodes: List(Int)) (flow: List(List(Int))) =
    match nodes with
        | [] -> flow
        | node :: rest ->
            flow
            |> recordCall([node, node + 1, node + 2])
            |> countNodes(rest)

let recursive cells (lists: List(List(Int))) (acc: Int) =
    match lists with
        | [] -> acc
        | first :: rest ->
            match first with
                | [] -> cells(rest)(acc)
                | _ :: inner -> cells(inner :: rest)(acc + 1)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + cells(countNodes([n, n + 1])([[], [], []]))(0))

0
|> loop(2000)
|> Ashes.IO.print
