// expect: 3 x:a7,b7|g7 y:c7|h7 z:d7| rest:e7| kept:a7,b7,c7,d7,e7
import Ashes.Collection.List.reverse
type Member =
    | name: Str
    | sites: List((Int, Str))
    | flows: List((Int, Str))

type Supply =
    | nextId: Int
    | sites: List((Int, Str))
    | flows: List((Int, Str))

let recursive takeSites first sites taken =
    match sites with
        | (id, occurrence) :: rest when id >= first -> takeSites(first)(rest)((id, occurrence) :: taken)
        | _ -> (reverse(taken), sites)

let recursive partition (bindings: List((Str, Int))) sites flows collected =
    match bindings with
        | [] -> (collected, sites)
        | (name, first) :: rest ->
            match (takeSites(first)(sites)([]), takeSites(first)(flows)([])) with
                | ((memberSites, remainingSites), (memberFlows, remainingFlows)) ->
                    let member = Member(name = name, sites = memberSites, flows = memberFlows)
                    in partition(rest)(remainingSites)(remainingFlows)(member :: collected)

let fresh k s = s + Ashes.Text.fromInt(k)

let build k = Supply(nextId = k, sites = [(9, fresh(k)("a")), (8, fresh(k)("b")), (5, fresh(k)("c")), (3, fresh(k)("d")), (1, fresh(k)("e"))], flows = [(9, fresh(k)("g")), (4, fresh(k)("h"))])

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)([n, n + 1] :: acc)

let recursive joinParts xs =
    match xs with
        | [] -> ""
        | (_, s) :: [] -> s
        | (_, s) :: rest -> s + "," + joinParts(rest)

let recursive render ms =
    match ms with
        | [] -> ""
        | Member { name = name, sites = sites, flows = flows } :: rest -> render(rest) + " " + name + ":" + joinParts(sites) + "|" + joinParts(flows)

let run k =
    (let result =
        let supply = build(k)
        in partition([("x", 8), ("y", 4), ("z", 3)])(supply.sites)(supply.flows)([])
    in
        let noise = churn(1000)([])
        in
            match result with
                | (members, rest) -> Ashes.Text.fromInt(Ashes.Collection.List.length(members) + Ashes.Collection.List.length(noise) - 1000) + render(members) + " rest:" + joinParts(rest) + "|")

let runKept k =
    (let supply = build(k)
    in
        let result = partition([("x", 8), ("y", 4), ("z", 3)])(supply.sites)(supply.flows)([])
        in
            let noise = churn(1000)([])
            in
                match result with
                    | (members, rest) -> Ashes.Text.fromInt(Ashes.Collection.List.length(members) + Ashes.Collection.List.length(noise) - 1000) + render(members) + " rest:" + joinParts(rest) + "| kept:" + joinParts(supply.sites))

7
|> runKept
|> Ashes.IO.print
