// expect: 32=row2;31=row3;30=row4;!1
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

let thunk f x =
    given (_u) -> f(x)

let later =
    (let pairs = found(30)
    in
        given (suffix) -> describe(pairs) + suffix)

let unused = thunk(describe)([])

let noise = churn(1000)([])

Ashes.IO.print(later("!") + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
