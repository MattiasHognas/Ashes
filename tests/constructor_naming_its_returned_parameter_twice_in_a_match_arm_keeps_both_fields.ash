// expect: 400
import Ashes.Internal.deepCopy as deepCopy
type Kind =
    | KValue
    | KType

type Def =
    | id: Int
    | sourceName: Str
    | compilerName: Str
    | kind: Kind
    | order: Int

type Expr =
    | EVar(Str)
    | EQual(Str, Str)

let defName definition =
    match definition with
        | Def { compilerName = compilerName, id = _id, sourceName = _s, kind = _k, order = _o } -> compilerName

let recursive findDef name defs =
    match defs with
        | [] -> None
        | (Def { sourceName = candidate } as definition) :: rest ->
            if candidate == name
            then
                definition
                |> deepCopy
                |> Some
            else findDef(name)(rest)

let resolveVar defs name =
    match findDef(name)(defs) with
        | Some(_definition) -> EQual(name)(name)
        | None -> EVar(name)

let exprLength e =
    match e with
        | EVar(n) -> Ashes.Text.byteLength(n)
        | EQual(a, b) -> Ashes.Text.byteLength(a) + Ashes.Text.byteLength(b)

let recursive mkDefs i acc =
    if i == 0
    then acc
    else mkDefs(i - 1)(Def(id = i, sourceName = "n" + Ashes.Text.fromInt(i), compilerName = "Mod.Some.Long.Compiler.Name.n" + Ashes.Text.fromInt(i), kind = KValue, order = i) :: acc)

let recursive drive defs i acc =
    if i == 0
    then acc
    else
        drive(defs)(i - 1)(acc + exprLength(resolveVar(defs)("n" + Ashes.Text.fromInt(i % 7 + 1))))

let defs = mkDefs(10)([])

0
|> drive(defs)(100)
|> Ashes.IO.print
