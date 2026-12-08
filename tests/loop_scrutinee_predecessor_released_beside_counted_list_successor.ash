// expect: \c.x7|#\b7.\c.x7|@\a7.#\b7.\c.x7| x7 c:U8 b8:T8 a8 x8 1000 900
type Ty =
    | TyName(Str)
    | TyAt(Int, Ty)

type Ex =
    | ExAt(Int, Ex)
    | ExNode(Int, Ex)
    | ExLambda(Str, Ex, Maybe(Ty))
    | ExVar(Str)

type Holder =
    | held: Ex
    | tag: Int

let recursive lambdaOf (expression: Ex) =
    match expression with
        | ExAt(_span, inner) -> lambdaOf(inner)
        | ExNode(_node, inner) -> lambdaOf(inner)
        | ExLambda(parameter, body, annotation) -> Some((parameter, body, annotation))
        | _ -> None

let recursive chainSeen (value: Ex) (seen: List(Ex)) =
    match lambdaOf(value) with
        | Some((_parameter, body, _annotation)) -> chainSeen(body)(value :: seen)
        | None -> (seen, value)

let recursive chainNames (value: Ex) (reversed: List((Str, Maybe(Ty)))) =
    match lambdaOf(value) with
        | Some((parameter, body, annotation)) -> chainNames(body)((parameter, annotation) :: reversed)
        | None -> (reversed, value)

let recursive describe (expression: Ex) =
    match expression with
        | ExAt(_, inner) -> "@" + describe(inner)
        | ExNode(_, inner) -> "#" + describe(inner)
        | ExLambda(name, body, _) -> "\\" + name + "." + describe(body)
        | ExVar(name) -> name

let recursive describeAll (items: List(Ex)) =
    match items with
        | [] -> ""
        | item :: rest -> describe(item) + "|" + describeAll(rest)

let recursive namesOf (items: List((Str, Maybe(Ty)))) =
    match items with
        | [] -> ""
        | (name, Some(TyName(t))) :: rest -> name + ":" + t + " " + namesOf(rest)
        | (name, _) :: rest -> name + " " + namesOf(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else
        churn(n - 1)(acc + Ashes.Text.length("c" + Ashes.Text.fromInt(n)) - Ashes.Text.length(Ashes.Text.fromInt(n)))

let build n =
    None
    |> ExLambda("a" + Ashes.Text.fromInt(n))(Some(TyName("T" + Ashes.Text.fromInt(n)))
    |> ExLambda("b" + Ashes.Text.fromInt(n))(ExLambda("c")(ExVar("x" + Ashes.Text.fromInt(n)))(Some(TyName("U" + Ashes.Text.fromInt(n)))))
    |> ExNode(1))
    |> ExAt(n)

let recursive repeat n acc =
    if n == 0
    then acc
    else
        match chainNames(build(n))([]) with
            | (params, _body) -> repeat(n - 1)(acc + Ashes.Collection.List.length(params))

let seenResult =
    (let holder = Holder(held = build(7), tag = 1)
    in chainSeen(holder.held)([]))

let namesResult =
    (let holder = Holder(held = build(8), tag = 2)
    in chainNames(holder.held)([]))

let spent = churn(1000)(0)

match seenResult with
    | (seen, last) ->
        match namesResult with
            | (names, lastNames) ->
                Ashes.IO.print(describeAll(seen) + " " + describe(last) + " " + namesOf(names) + describe(lastNames) + " " + Ashes.Text.fromInt(spent) + " " + Ashes.Text.fromInt(repeat(300)(0)))
