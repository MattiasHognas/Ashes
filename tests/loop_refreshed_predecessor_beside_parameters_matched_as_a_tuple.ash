// expect: 12=c1!;11=b1!;10=a1!;|22=c2!;21=b2!;20=a2!;|32=c3!;31=b3!;30=a3!;1000
type Shape =
    | Leaf
    | Arrow(Shape, Shape, Maybe(Shape))
    | Var(Int)
    | Named(Str)

let pin formal actual substitution =
    match formal with
        | Var(id) -> Some((id, actual) :: substitution)
        | _ -> None

let recursive pinRows formal proven substitution =
    match (formal, proven) with
        | (Arrow(_p, result, row), Arrow(_q, provenResult, provenRow)) ->
            let pinned =
                match (row, provenRow) with
                    | (Some(formalRow), Some(actual)) -> pin(formalRow)(actual)(substitution)
                    | _ -> Some(substitution)
            in
                match pinned with
                    | Some(next) -> pinRows(result)(provenResult)(next)
                    | None -> None
        | _ -> Some(substitution)

let named text = Some(Named(text + "!"))

let formalOf i =
    Arrow(Leaf)(Arrow(Leaf)(Arrow(Leaf)(Arrow(Leaf)(Leaf)(None))(Some(Var(i + 2))))(Some(Var(i + 1))))(Some(Var(i)))

let provenOf i =
    (let suffix = Ashes.Text.fromInt(i)
    in
        "a" + suffix
        |> named
        |> Arrow(Leaf)("b" + suffix
        |> named
        |> Arrow(Leaf)("c" + suffix
        |> named
        |> Arrow(Leaf)(Arrow(Leaf)(Leaf)(None)))))

let recursive describe pairs =
    match pairs with
        | [] -> ""
        | (id, Named(name)) :: rest -> Ashes.Text.fromInt(id) + "=" + name + ";" + describe(rest)
        | (id, _) :: rest -> Ashes.Text.fromInt(id) + "=?;" + describe(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) + "x" :: acc)

let recursive gather i acc =
    if i == 0
    then acc
    else
        match pinRows(formalOf(i * 10))(provenOf(i))([]) with
            | Some(pairs) -> gather(i - 1)(describe(pairs) :: acc)
            | None -> gather(i - 1)("none" :: acc)

let kept = gather(3)([])

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.join("|")(kept) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
