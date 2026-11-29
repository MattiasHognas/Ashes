// expect: 20
type Ty =
    | TInt
    | TVar(Int)

type Constraint =
    | traitName: Str
    | typeArguments: List(Ty)

let recursive size items =
    match items with
        | [] -> 0
        | _ :: rest -> 1 + size(rest)

let stableKey constraint =
    match constraint with
        | Constraint { traitName = traitName, typeArguments = typeArguments } ->
            traitName + Ashes.Text.fromInt(size(typeArguments))

let recursive removeDuplicates constraints =
    match constraints with
        | [] -> []
        | head :: tail ->
            let key = stableKey(head)
            in
                let recursive skipDuplicates remaining =
                    match remaining with
                        | [] -> []
                        | candidate :: rest ->
                            if stableKey(candidate) == key
                            then skipDuplicates(rest)
                            else candidate :: rest
                in
                    head :: removeDuplicates(skipDuplicates(tail))

let make (k: Int) = [Constraint(traitName = "Eq", typeArguments = [TVar(k)]), Constraint(traitName = "Eq", typeArguments = [TVar(k)]), Constraint(traitName = "Show", typeArguments = [TInt, TVar(k)])]

let recursive rounds (k: Int) (total: Int) =
    if k == 0
    then total
    else
        rounds(k - 1)(total + Ashes.Collection.List.length(k
        |> make
        |> removeDuplicates))

0
|> rounds(10)
|> Ashes.IO.print
