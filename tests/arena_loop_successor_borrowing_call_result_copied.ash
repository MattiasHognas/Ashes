// expect: 131
import Ashes.Collection.Map.MapTree
type Summary =
    | name: Str
    | stages: List(Int)
    | flow: List(Str)

let siblingSummary (name: Str) (indexed: MapTree(Str, Summary)) = Ashes.Collection.Map.getStr(name)(indexed)

let recursive zip (stages: List(Int)) =
    match stages with
        | [] -> []
        | s :: rest -> (s, "x" + Ashes.Text.fromInt(s)) :: zip(rest)

let recursive sibling sites summaries demands flows =
    match sites with
        | [] -> (demands, Ashes.Collection.List.reverse(flows))
        | (node, name) :: rest ->
            match siblingSummary(name)(summaries) with
                | Some(Summary { stages = stages, flow = flow }) -> sibling(rest)(summaries)((node, zip(stages)) :: demands)((node, flow) :: flows)
                | None -> sibling(rest)(summaries)(demands)((node, []) :: flows)

let recursive textLength (items: List(Str)) =
    match items with
        | [] -> 0
        | item :: rest -> Ashes.Text.length(item) + textLength(rest)

let recursive flowText flows =
    match flows with
        | [] -> 0
        | (node, texts) :: rest -> node + textLength(texts) + flowText(rest)

let recursive rounds (k: Int) (total: Int) =
    if k == 0
    then total
    else
        let summaries =
            Ashes.Collection.Map.empty
            |> Ashes.Collection.Map.setStr("a")(Summary(name = "a", stages = [k, 2], flow = ["f" + Ashes.Text.fromInt(k)]))
            |> Ashes.Collection.Map.setStr("b")(Summary(name = "b", stages = [3], flow = []))
        in
            match sibling([(1, "a"), (2, "b"), (3, "c")])(summaries)([])([]) with
                | (demands, flows) -> rounds(k - 1)(total + Ashes.Collection.List.length(demands) + Ashes.Collection.List.length(flows) + flowText(flows))

0
|> rounds(10)
|> Ashes.IO.print
