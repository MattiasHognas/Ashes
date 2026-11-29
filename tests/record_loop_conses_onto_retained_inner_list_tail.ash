// expect: 9
// A loop updates a record field with a list of lists rebuilt by consing onto each matched inner
// list (`(argument :: sources) :: ...`). The read of `sources` already retains it before its
// pattern owner is released, so the new cell takes that reference instead of a second one, and
// each predecessor's inner lists are released.
type FlowCount =
    | calls: Int
    | flow: List(List(Int))

let recursive recordCall (arguments: List(Int)) (flow: List(List(Int))) =
    match (arguments, flow) with
        | (argument :: restArguments, sources :: restFlow) -> (argument :: sources) :: recordCall(restArguments)(restFlow)
        | _ -> flow

let recursive countRecord (nodes: List(Int)) (count: FlowCount) =
    match nodes with
        | [] -> count
        | node :: rest -> countRecord(rest)((count with calls = count.calls + 1, flow = recordCall([node, node + 1, node + 2])(count.flow)))

let recursive cells (lists: List(List(Int))) (acc: Int) =
    match lists with
        | [] -> acc
        | first :: rest -> cells(rest)(acc + Ashes.Collection.List.length(first))

let counted (n: Int) =
    match FlowCount(calls = 0, flow = [[], [], []]) |> countRecord([n, n + 1, n + 2]) with
        | FlowCount { calls = calls, flow = flow } -> cells(flow)(0)

1
|> counted
|> Ashes.Text.fromInt
|> Ashes.IO.print
