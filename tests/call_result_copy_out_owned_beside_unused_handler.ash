// expect: v,k,a
// A call result copied onto the counted heap at the call. An unused handler in the program puts the
// copy behind a live-posts guard; the value read back after the guard still owns the copy, or no
// copied result was ever released.
capability Probe =
    | probeGet : Unit -> Str

let probeHandle (probeN: Int) =
    handle perform Probe.probeGet(Unit) + Ashes.Text.fromInt(probeN) with
        | Probe.probeGet(probeU) -> resume("t")

type TypeExpr =
    | TypeNamed(Str)
    | TypeApplied(Str, List(TypeExpr))

let recursive headNames (typeExpr: TypeExpr) (names: List(Str)) =
    match typeExpr with
        | TypeNamed(name) ->
            if Ashes.Text.length(name) == 1
            then name :: names
            else names
        | TypeApplied(_name, arguments) -> headNamesOf(arguments)(names)
and headNamesOf (typeExprs: List(TypeExpr)) (names: List(Str)) =
    match typeExprs with
        | [] -> names
        | head :: rest ->
            names
            |> headNames(head)
            |> headNamesOf(rest)

[]
|> headNamesOf([TypeNamed("a"), TypeApplied("Map")([TypeNamed("k"), TypeNamed("Int"), TypeNamed("v")])])
|> Ashes.Text.join(",")
|> Ashes.IO.print
