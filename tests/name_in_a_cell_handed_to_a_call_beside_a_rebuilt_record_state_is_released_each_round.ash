// A loop over a record state stores each round's name in a constructor cell handed to the call that
// answers the next map, and rebuilds the record around the answer. The cell only borrows the name:
// the map keeps a reference of its own, and no reference of the round is left behind.
// expect: 12
import Ashes.Collection.Map.MapTree
type CtValue =
    | CtUnit
    | CtClosure(Str, CtValue)

type ScanState =
    | temps: MapTree(Int, Maybe(CtValue))
    | seen: Int

let setAssociation (key: Int) (value: CtValue) (entries: MapTree(Int, Maybe(CtValue))) = Ashes.Collection.Map.setInt(key)(Some(value))(entries)

let recursive scan instructions (state: ScanState) =
    match instructions with
        | [] -> state.seen + Ashes.Collection.Map.size(state.temps)
        | (dest, fnLabel, envSize) :: tail ->
            let nextTemps =
                setAssociation(dest)(CtClosure(fnLabel)(CtUnit))(state.temps)
            in scan(tail)(ScanState(temps = nextTemps, seen = state.seen + 1))

let recursive build (n: Int) acc =
    if n == 0
    then acc
    else build(n - 1)((n, "lambda_" + Ashes.Text.fromInt(n), n - n / 2 * 2) :: acc)

ScanState(temps = Ashes.Collection.Map.empty, seen = 0)
|> scan(build(6)([]))
|> Ashes.IO.print
