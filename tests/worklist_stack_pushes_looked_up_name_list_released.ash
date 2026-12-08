// expect: 18
import Ashes.Collection.Map.MapTree
type alias NameSet = MapTree(Str, Bool)

type alias Adjacency = MapTree(Str, List(Str))

type DfsFrame =
    | Visit(List(Str))
    | Exit(Str)

let containsName (name: Str) (names: NameSet) =
    match Ashes.Collection.Map.getStr(name)(names) with
        | Some(_present) -> true
        | None -> false

let targetsOf (adj: Adjacency) (name: Str) =
    match Ashes.Collection.Map.getStr(name)(adj) with
        | Some(targets) -> targets
        | None -> []

let recursive computePostOrder (roots: List(Str)) (stack: List(DfsFrame)) (adj: Adjacency) (visited: NameSet) (postOrder: List(Str)) =
    match stack with
        | Visit([]) :: rest -> computePostOrder(roots)(rest)(adj)(visited)(postOrder)
        | Visit(name :: more) :: rest ->
            if containsName(name)(visited)
            then computePostOrder(roots)(Visit(more) :: rest)(adj)(visited)(postOrder)
            else
                computePostOrder(roots)(Visit(targetsOf(adj)(name)) :: Exit(name) :: Visit(more) :: rest)(adj)(Ashes.Collection.Map.setStr(name)(true)(visited))(postOrder)
        | Exit(name) :: rest -> computePostOrder(roots)(rest)(adj)(visited)(name :: postOrder)
        | [] ->
            match roots with
                | [] -> postOrder
                | root :: rest -> computePostOrder(rest)([Visit([root])])(adj)(visited)(postOrder)

let recursive computeSccs (order: List(Str)) (stack: List(List(Str))) (predecessors: Adjacency) (visited: NameSet) (component: List(Str)) (components: List(List(Str))) =
    match stack with
        | [] :: rest -> computeSccs(order)(rest)(predecessors)(visited)(component)(components)
        | (name :: more) :: rest ->
            if containsName(name)(visited)
            then computeSccs(order)(more :: rest)(predecessors)(visited)(component)(components)
            else
                computeSccs(order)(targetsOf(predecessors)(name) :: more :: rest)(predecessors)(Ashes.Collection.Map.setStr(name)(true)(visited))(name :: component)(components)
        | [] ->
            let finished =
                match component with
                    | [] -> components
                    | _ -> component :: components
            in
                match order with
                    | [] -> finished
                    | head :: tail ->
                        if containsName(head)(visited)
                        then computeSccs(tail)([])(predecessors)(visited)([])(finished)
                        else computeSccs(tail)([[head]])(predecessors)(visited)([])(finished)

let nm (i: Int) = "n" + Ashes.Text.fromInt(i)

let recursive buildAdj (i: Int) (adj: Adjacency) =
    if i == 0
    then adj
    else
        adj
        |> Ashes.Collection.Map.setStr(nm(i))([nm(i % 7 + 1), nm(i % 3 + 1)])
        |> buildAdj(i - 1)

let recursive buildPred (i: Int) (adj: Adjacency) =
    if i == 0
    then adj
    else
        adj
        |> Ashes.Collection.Map.setStr(nm(i))([nm(i % 5 + 1), nm(i % 2 + 1)])
        |> buildPred(i - 1)

let recursive names (i: Int) (acc: List(Str)) =
    if i == 0
    then acc
    else names(i - 1)(nm(i) :: acc)

let sccsOf (adj: Adjacency) (pred: Adjacency) =
    computeSccs(names(10)([]))([])(pred)(Ashes.Collection.Map.empty)([])([])

let recursive loop (n: Int) (adj: Adjacency) (pred: Adjacency) (total: Int) =
    if n == 0
    then total
    else
        loop(n - 1)(adj)(pred)(total + Ashes.Collection.List.length(sccsOf(adj)(pred)))

0
|> loop(3)(buildAdj(10)(Ashes.Collection.Map.empty))(buildPred(10)(Ashes.Collection.Map.empty))
|> Ashes.Text.fromInt
|> Ashes.IO.print
