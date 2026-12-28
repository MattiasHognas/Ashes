// expect: 12=row2;11=row3;10=row4;|22=tag2;21=tag3;20=tag4;|1000|3000 3000
// Two loops of the same shape keep a call's result in the same slot. The let each result is bound
// by is noted per loop: noted per slot, the second loop's note replaced the first's before the back
// edges were resolved, and the first loop kept every earlier result. Each loop runs 1,000 times, and
// the results are read after 1,000 further allocations.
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

let recursive tags arity functionType substitution =
    if arity == 0
    then Some(substitution)
    else
        match functionType with
            | Arrow(_parameter, result, row) ->
                let tagged =
                    match row with
                        | None -> Some(substitution)
                        | Some(formalRow) -> pin(formalRow)(Named("tag" + Ashes.Text.fromInt(arity)))(substitution)
                in
                    match tagged with
                        | Some(next) -> tags(arity - 1)(result)(next)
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
    else churn(n - 1)(Ashes.Text.fromInt(n) + "x" :: acc)

let foundRows i =
    match rows(4)(shapeOf(i))([]) with
        | Some(pairs) -> pairs
        | None -> []

let foundTags i =
    match tags(4)(shapeOf(i))([]) with
        | Some(pairs) -> pairs
        | None -> []

let recursive countRows i total =
    if i == 0
    then total
    else
        countRows(i - 1)(total + Ashes.Collection.List.length(foundRows(i)))

let recursive countTags i total =
    if i == 0
    then total
    else
        countTags(i - 1)(total + Ashes.Collection.List.length(foundTags(i)))

let keptRows = foundRows(10)

let keptTags = foundTags(20)

let noise = churn(1000)([])

let counts =
    Ashes.Text.fromInt(countRows(1000)(0)) + " " + Ashes.Text.fromInt(countTags(1000)(0))

Ashes.IO.print(describe(keptRows) + "|" + describe(keptTags) + "|" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "|" + counts)
