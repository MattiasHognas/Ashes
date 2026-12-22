// expect: used! 40
// The same loop beside a used declining helper, called once, its result printed first.
import Ashes.Collection.Map.MapTree
type Kind =
    | Concat(Int, Int, Int, Bool)
    | ConcatN(Int, List(Int), Bool)
    | Other(Int)

type Plan =
    | folds: MapTree(Int, Kind)
    | count: Int

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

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
                let folded = ConcatN(target)(parts)(managed)
                in
                    plan
                    |> addFold(target)(folded)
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

0
|> drive(10)
|> Ashes.IO.print
