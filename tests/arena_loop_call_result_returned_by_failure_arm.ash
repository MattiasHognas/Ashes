// expect: a1!,a1?,1:b!,1:b?,2:3:c!,2:3:c?,324
type Item =
    | Plain(Str)
    | At(Int, Item)

type Res =
    | items: List(Item)
    | error: Maybe(Str)

let recursive wrap (span: Int) values =
    match values with
        | [] -> []
        | head :: tail -> At(span)(head) :: wrap(span)(tail)

let recursive expandOne item =
    match item with
        | At(span, inner) ->
            match expandOne(inner) with
                | Res { items = items, error = None } -> Res(items = wrap(span)(items), error = None)
                | failure -> failure
        | Plain(s) ->
            if s == "bad"
            then Res(items = [], error = Some("bad " + s))
            else Res(items = [Plain(s + "!"), Plain(s + "?")], error = None)

let recursive expandAll remaining reversed =
    match remaining with
        | [] -> Res(items = Ashes.Collection.List.reverse(reversed), error = None)
        | head :: tail ->
            match expandOne(head) with
                | Res { items = items, error = None } ->
                    reversed
                    |> Ashes.Collection.List.append(Ashes.Collection.List.reverse(items))
                    |> expandAll(tail)
                | failure -> failure

let recursive show item =
    match item with
        | Plain(s) -> s
        | At(n, inner) -> Ashes.Text.fromInt(n) + ":" + show(inner)

let recursive showAll items =
    match items with
        | [] -> ""
        | x :: rest -> show(x) + "," + showAll(rest)

let run (k: Int) =
    match expandAll([Plain("a" + Ashes.Text.fromInt(k)), At(k)(Plain("b")), Plain("c")
    |> At(3)
    |> At(2)])([]) with
        | Res { items = items, error = None } -> showAll(items)
        | Res { error = Some(e) } -> e

let recursive rounds (k: Int) (acc: Int) =
    if k == 0
    then acc
    else
        rounds(k - 1)(acc + Ashes.Text.length(run(k)))

Ashes.IO.print(run(1) + Ashes.Text.fromInt(rounds(10)(0)))
