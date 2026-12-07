// expect: 6216
type Ty =
    | TInt
    | TNamed(Str, List(Ty))

type Constraint =
    | traitName: Str
    | args: List(Ty)

let recursive zipStages (requirements: List(Constraint)) stages fallback =
    match requirements with
        | [] -> []
        | requirement :: rest ->
            match stages with
                | first :: tail -> (requirement, first) :: zipStages(rest)(tail)(fallback)
                | [] -> (requirement, fallback) :: zipStages(rest)([])(fallback)

let keyOf (c: Constraint) =
    c.traitName + "/" + Ashes.Text.fromInt(Ashes.Collection.List.length(c.args))

let recursive dedupe constraints =
    match constraints with
        | [] -> []
        | head :: tail ->
            let key = keyOf(head)
            in
                let recursive skip remaining =
                    match remaining with
                        | [] -> []
                        | candidate :: rest ->
                            if keyOf(candidate) == key
                            then skip(rest)
                            else candidate :: rest
                in
                    head :: dedupe(skip(tail))

let canonical constraints =
    constraints
    |> Ashes.Collection.List.sortBy(given (left) ->
        given (right) -> keyOf(left) <= keyOf(right))
    |> dedupe

let requirementsLeft (flag: Bool) (constraints: List(Constraint)) =
    if flag
    then constraints |> canonical
    else constraints

let substitute (n: Int) (c: Constraint) = Constraint(traitName = c.traitName + Ashes.Text.fromInt(n), args = TNamed("x")([TInt]) :: c.args)

let recursive resolved (n: Int) demands =
    match demands with
        | [] -> []
        | (constraint, stage) :: rest ->
            let reduced =
                [constraint, Constraint(traitName = "Eq", args = [])]
                |> Ashes.Collection.List.map(substitute(n))
                |> requirementsLeft(n > 0)
            in
                rest
                |> resolved(n)
                |> Ashes.Collection.List.append(zipStages(reduced)([])(stage))

let recursive total (pairs: List((Constraint, Int))) (acc: Int) =
    match pairs with
        | [] -> acc
        | (Constraint { traitName = name, args = args }, stage) :: rest -> total(rest)(acc + stage + Ashes.Collection.List.length(args) + Ashes.Text.length(name))

let recursive churn (k: Int) (acc: List(Str)) =
    if k == 0
    then Ashes.Collection.List.length(acc)
    else churn(k - 1)("x" + Ashes.Text.fromInt(k) :: acc)

let probe (n: Int) =
    (let pairs = resolved(n)([(Constraint(traitName = "Show", args = [TInt]), n), (Constraint(traitName = "Ord", args = []), n + 1)])
    in churn(1000)([]) + total(pairs)(0))

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else loop(n - 1)(acc + probe(n))

0
|> loop(6)
|> Ashes.Text.fromInt
|> Ashes.IO.print
