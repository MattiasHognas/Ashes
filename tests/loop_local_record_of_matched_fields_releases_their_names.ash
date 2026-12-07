// expect: 3031140
type Ty =
    | TInt
    | TNamed(Str, List(Ty))

type Constraint =
    | traitName: Str
    | args: List(Ty)

let keyOf (c: Constraint) =
    c.traitName + "/" + Ashes.Text.fromInt(Ashes.Collection.List.length(c.args))

let recursive keyExists key (constraints: List(Constraint)) =
    match constraints with
        | [] -> false
        | head :: tail ->
            if keyOf(head) == key
            then true
            else keyExists(key)(tail)

let recursive firstMissing (candidates: List(Constraint)) available =
    match candidates with
        | [] -> None
        | Constraint { traitName = traitName, args = args } :: tail ->
            let candidate = Constraint(traitName = traitName, args = args)
            in
                if keyExists(keyOf(candidate))(available)
                then firstMissing(tail)(available)
                else Some((traitName, args))

let validate inferred written =
    match firstMissing(inferred)(written) with
        | Some((traitName, args)) -> (traitName, Ashes.Collection.List.length(args))
        | None -> ("ok", 0)

let mk (n: Int) = [Constraint(traitName = "Show" + Ashes.Text.fromInt(n), args = [TInt]), Constraint(traitName = "Eq" + Ashes.Text.fromInt(n), args = [TNamed("x")([])])]

let recursive churn (k: Int) (acc: List(Str)) =
    if k == 0
    then Ashes.Collection.List.length(acc)
    else churn(k - 1)("x" + Ashes.Text.fromInt(k) :: acc)

let probe (n: Int) =
    match validate(mk(n))([Constraint(traitName = "Show" + Ashes.Text.fromInt(n), args = [TInt])]) with
        | (name, count) ->
            churn(1000)([]) + Ashes.Text.length(name) * 10 + count + (if name == "Eq" + Ashes.Text.fromInt(n)
            then 100000
            else 0)

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n))

0
|> loop(30)
|> Ashes.Text.fromInt
|> Ashes.IO.print
