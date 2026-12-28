// A scan over instructions keeps a record of two maps. One arm stores the instruction's name in a
// constructor cell handed to the call answering the next map and rebuilds the record; the others
// pass the record on or reset it. The name's reference is released on every round.
// expect: 19
import Ashes.Collection.Map.MapTree
type CtValue =
    | CtUnit
    | CtInt(Int)
    | CtStr(Str)
    | CtClosure(Str, CtValue)
    | CtAdt(Int, List(CtValue))

type Kind =
    | LoadConstInt(Int, Int)
    | MakeClosure(Int, Str, Int, Int)
    | Label(Str)
    | Other(Int)

type Instr =
    | instruction: Kind
    | location: Int

type ScanState =
    | temps: MapTree(Int, Maybe(CtValue))
    | slots: MapTree(Int, Maybe(CtValue))

let setAssociation (key: Int) (value: CtValue) (entries: MapTree(Int, Maybe(CtValue))) = Ashes.Collection.Map.setInt(key)(Some(value))(entries)

let removeAssociation (key: Int) (entries: MapTree(Int, Maybe(CtValue))) =
    match Ashes.Collection.Map.getInt(key)(entries) with
        | Some(Some(_)) -> Ashes.Collection.Map.setInt(key)(None)(entries)
        | _ -> entries

let noAssociations : MapTree(Int, Maybe(CtValue)) = Ashes.Collection.Map.empty

let rewrite (instructions: List(Instr)) =
    (let recursive scan instructions (state: ScanState) acc =
        match instructions with
            | [] -> Ashes.Collection.List.reverse(acc)
            | (Instr { instruction = inst, location = loc } as irInst) :: tail ->
                match inst with
                    | LoadConstInt(target, v) ->
                        let nextTemps = setAssociation(target)(CtInt(v))(state.temps)
                        in scan(tail)(ScanState(temps = nextTemps, slots = state.slots))(irInst :: acc)
                    | MakeClosure(dest, fnLabel, envTemp, envSize) ->
                        let nextTemps =
                            if envSize == 0
                            then
                                setAssociation(dest)(CtClosure(fnLabel)(CtUnit))(state.temps)
                            else removeAssociation(dest)(state.temps)
                        in scan(tail)(ScanState(temps = nextTemps, slots = state.slots))(irInst :: acc)
                    | Label(_) -> scan(tail)(ScanState(temps = noAssociations, slots = noAssociations))(irInst :: acc)
                    | _ -> scan(tail)(state)(irInst :: acc)
    in scan(instructions)(ScanState(temps = noAssociations, slots = noAssociations))([]))

let recursive build (n: Int) acc =
    if n == 0
    then acc
    else build(n - 1)(Instr(instruction = LoadConstInt(n)(n), location = n) :: Instr(instruction = MakeClosure(n + 100)("lambda_" + Ashes.Text.fromInt(n))(0)(n - n / 2 * 2), location = n) :: Instr(instruction = Other(n), location = n) :: acc)

[Instr(instruction = Label("end"), location = 0)]
|> build(6)
|> rewrite
|> Ashes.Collection.List.length
|> Ashes.IO.print
