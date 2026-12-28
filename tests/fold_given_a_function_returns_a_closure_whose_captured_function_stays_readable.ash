// expect: 40 3
// A program declaring a non-regular type asks every function value it applies for the owners behind
// the closure returned. A library fold given a function returns a closure holding it, and is not
// to copy that closure without what the function itself captured.
import Ashes.Collection.Map.MapTree
type Tree(a) =
    | Leaf
    | Branch(a, Tree((a, a)))

let depth (t: Tree(Int)) =
    match t with
        | Leaf -> 0
        | Branch(n, _) -> n

type Kind =
    | Concat(Int, Int, Int, Bool)
    | ConcatN(Int, List(Int), Bool)
    | Other(Int)

type Plan =
    | folds: MapTree(Int, Kind)
    | count: Int

let addFold (target: Int) (folded: Kind) (plan: Plan) =
    match plan with
        | Plan { folds = folds, count = count } -> Plan(folds = Ashes.Collection.Map.setInt(target)(folded)(folds), count = count + 1)

let partsOf (left: Int) (right: Int) = [left, right, left + right]

let recursive collect (insts: List(Kind)) (plan: Plan) =
    match insts with
        | [] -> plan
        | Concat(target, left, right, managed) :: tail ->
            let parts = partsOf(left)(right)
            in
                plan
                |> addFold(target)(ConcatN(target)(parts)(managed))
                |> collect(tail)
        | _ :: tail -> collect(tail)(plan)

let sizeOf (plan: Plan) =
    plan.folds
    |> Ashes.Collection.Map.toList
    |> Ashes.Collection.List.length

let recursive drive (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        let plan = collect([Other(1), Concat(10)(7)(9)(true), Concat(20)(2)(3)(true)])(Plan(folds = Ashes.Collection.Map.empty, count = 0))
        in drive(i - 1)(acc + sizeOf(plan) + plan.count)

Ashes.IO.print(Ashes.Text.fromInt(drive(10)(0)) + " " + Ashes.Text.fromInt(Leaf
|> Branch(3)
|> depth))
