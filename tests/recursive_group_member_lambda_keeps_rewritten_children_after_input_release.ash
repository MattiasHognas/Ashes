// expect: p0x0 p0y0 p1x1 p1y1 p2x2 p2y2 1000
type Expr =
    | Var(Str)
    | Wrap(Expr)
    | Record(List((Str, Expr)))

let recursive rewrite stage expression =
    match expression with
        | Var(name) -> Var(stage + name)
        | Wrap(inner) ->
            inner
            |> rewrite(stage)
            |> Wrap
        | Record(fields) ->
            fields
            |> rewriteFields(rewrite(stage))
            |> Record
and rewriteFields child fields =
    Ashes.Collection.List.map(given (field) ->
        match field with
            | (name, value) -> (name, child(value)))(fields)

let tree (n: Int) = Record([("a", Var("x" + Ashes.Text.fromInt(n))), ("b", Wrap(Var("y" + Ashes.Text.fromInt(n))))])

let recursive names expression =
    match expression with
        | Var(name) -> [name]
        | Wrap(inner) -> names(inner)
        | Record(fields) -> namesOf(fields)
and namesOf fields =
    match fields with
        | [] -> []
        | (_, value) :: rest ->
            rest
            |> namesOf
            |> Ashes.Collection.List.append(names(value))

let recursive noise (k: Int) acc =
    if k == 0
    then acc
    else noise(k - 1)("noise" + Ashes.Text.fromInt(k) :: acc)

let recursive rewritten (n: Int) acc =
    if n == 3
    then Ashes.Collection.List.reverse(acc)
    else
        rewritten(n + 1)(rewrite("p" + Ashes.Text.fromInt(n))(tree(n)) :: acc)

let results = rewritten(0)([])

let junk =
    []
    |> noise(1000)
    |> Ashes.Collection.List.length

let thunk f x =
    given (_u) -> f(x)

Ashes.IO.print(Ashes.Text.join(" ")(results
|> Ashes.Collection.List.map(given (r) -> ("r", r))
|> namesOf) + " " + Ashes.Text.fromInt(junk))
