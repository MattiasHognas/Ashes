// A rebuild conses onto an inner list matched out of its parameter:
// `(argument :: sources) :: recordCall(restArguments)(restFlow)`. The matched list is read through
// a reference made for the cell, and the cell took a second one of its own, left to nobody: a cell
// for every inner list of every round. The rebuild runs over 0, 1, 2 and 100,000 rounds, and every
// result is read after 1,000 further allocations.
// expect: 0|6|15|3750225000|30001200000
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
                | value :: inner -> cells(inner :: rest)(acc + value)

let recursive upTo (n: Int) (acc: List(Int)) =
    if n <= 0
    then acc
    else upTo(n - 1)(n :: acc)

let recursive noise (i: Int) (acc: List(Str)) =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let once (n: Int) =
    (let flow =
        countNodes(upTo(n)([]))([[], [], []])
    in
        let count = noise(1000)([])
        in cells(flow)(count - 1000))

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        loop(n - 1)(acc + cells(countNodes([n, n + 1])([[], [], []]))(0))

Ashes.IO.print(Ashes.Text.fromInt(once(0)) + "|" + Ashes.Text.fromInt(once(1)) + "|" + Ashes.Text.fromInt(once(2)) + "|" + Ashes.Text.fromInt(once(50000)) + "|" + Ashes.Text.fromInt(loop(100000)(0)))
