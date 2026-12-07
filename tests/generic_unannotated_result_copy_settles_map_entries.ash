// expect: 5
import Ashes.Collection.Map.MapTree
type Ty =
    | TInt
    | TVar(Int)
    | TList(Ty)
    | TName(Str)
    | TApp(Str, List(Ty))

type Constraint =
    | traitName: Str
    | typeArguments: List(Ty)

type Inst =
    | arguments: List(Ty)
    | evidenceDemands: List((Constraint, Int))

type Table =
    | count: Int
    | instantiations: MapTree(Int, Inst)

type Note =
    | Other(Int)
    | InstNote(Int, List((Constraint, Int)))

let apply (n: Int) (t: Ty) =
    match t with
        | TVar(v) ->
            if v == n
            then TApp("List")([TName("Int")])
            else t
        | other -> other

let recursive resolveTypes (n: Int) (types: List(Ty)) =
    match types with
        | [] -> []
        | head :: tail -> apply(n)(head) :: resolveTypes(n)(tail)

let recursive resolveDemands n demands =
    match demands with
        | [] -> []
        | (Constraint { traitName = name, typeArguments = arguments }, stage) :: rest -> (Constraint(traitName = name, typeArguments = resolveTypes(n)(arguments)), stage) :: resolveDemands(n)(rest)

let settle (n: Int) (table: Table) (note: Note) =
    match note with
        | Other(_k) -> table
        | InstNote(node, demands) -> table with instantiations = Ashes.Collection.Map.setInt(node)(Inst(arguments = [], evidenceDemands = resolveDemands(n)(demands)))(table.instantiations)

let recursive settleAll (n: Int) (notes: List(Note)) (table: Table) =
    match notes with
        | [] -> table
        | head :: tail ->
            head
            |> settle(n)(table)
            |> settleAll(n)(tail)

let notesOf (n: Int) = [InstNote(3)([(Constraint(traitName = "Ord", typeArguments = [TVar(n)]), 2)])]

let probe (n: Int) =
    (let table =
        settleAll(n)(notesOf(n))(Table(count = 0, instantiations = Ashes.Collection.Map.empty))
    in Ashes.Collection.Map.size(table.instantiations))

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n))

0
|> loop(5)
|> Ashes.Text.fromInt
|> Ashes.IO.print
