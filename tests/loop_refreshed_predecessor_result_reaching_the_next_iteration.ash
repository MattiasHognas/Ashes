// expect: 12=row2;11=row3;10=row4;|22=row2;21=row3;20=row4;|32=row2;31=row3;30=row4;|
type Shape =
    | Leaf
    | Arrow(Shape, Shape, Maybe(Shape))
    | Var(Int)
    | Named(Str)

let pin formal actual substitution =
    match formal with
        | Var(id) -> Some((id, actual) :: substitution)
        | _ -> None

let recursive rows arity functionType substitution =
    if arity == 0
    then Some(substitution)
    else
        match functionType with
            | Arrow(_parameter, result, row) ->
                let pinned =
                    match row with
                        | None -> Some(substitution)
                        | Some(formalRow) -> pin(formalRow)(Named("row" + Ashes.Text.fromInt(arity)))(substitution)
                in
                    match pinned with
                        | Some(next) -> rows(arity - 1)(result)(next)
                        | None -> None
            | _ -> None

let shapeOf i =
    Arrow(Leaf)(Arrow(Leaf)(Arrow(Leaf)(Arrow(Leaf)(Leaf)(None))(Some(Var(i + 2))))(Some(Var(i + 1))))(Some(Var(i)))

let recursive describe pairs =
    match pairs with
        | [] -> ""
        | (id, Named(name)) :: rest -> Ashes.Text.fromInt(id) + "=" + name + ";" + describe(rest)
        | (id, _) :: rest -> Ashes.Text.fromInt(id) + "=?;" + describe(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) + "x" :: [])

let found i =
    match rows(4)(shapeOf(i))([]) with
        | Some(pairs) -> pairs
        | None -> []

let recursive gather i acc =
    if i == 0
    then acc
    else
        let noise = churn(100)([])
        in gather(i - 1)(found(i * 10) :: acc)

let recursive show lists =
    match lists with
        | [] -> ""
        | pairs :: rest -> describe(pairs) + "|" + show(rest)

[]
|> gather(3)
|> show
|> Ashes.IO.print
