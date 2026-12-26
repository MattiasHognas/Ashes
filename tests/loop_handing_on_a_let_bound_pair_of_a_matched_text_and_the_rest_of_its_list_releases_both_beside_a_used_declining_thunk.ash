// expect: used! 14 25 24 14 28 28 14 1 14 13 14 13 13 26 40 13 2 13 12 14 22 12 24 51 12 3 12 11 13 11 11 22 61 11 4 11 10 13 20 10 20 70 10 1004 10 10 12 20 10 20 60 10 1004 13 10 12 20 10 20 60 10 1004 12 9
// A loop over a pair of a text and a list matches the list and hands on a let-bound pair of its
// first text and the rest. The pair took a reference to each, and only a pair of texts gave its
// references back, so every turn kept both. The pair is also left unused on a branch, chained,
// renamed, handed on twice, put in a list and answered, and its first part is a constructor cell.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Item =
    | Item(Str, List(Str))
    | Nothing

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let size pair =
    match pair with
        | (s, js) -> Ashes.Text.byteLength(s) * 10 + Ashes.Collection.List.length(js)

let recursive items n acc =
    if n == 0
    then acc
    else
        items(n - 1)(Item(Ashes.Text.fromInt(n))(churn(2)([])) :: acc)

let recursive matched i n last =
    if i == n
    then size(last)
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in matched(i + 1)(n)(w)
            | _ -> matched(i + 1)(n)(last)

let recursive byTurns i n last =
    if i == n
    then size(last)
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    if i % 2 == 0
                    then byTurns(i + 1)(n)(last)
                    else byTurns(i + 1)(n)(w)
            | _ -> byTurns(i + 1)(n)(last)

let recursive chained i n last =
    if i == n
    then size(last)
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    let v = (h + "y", t)
                    in
                        if i % 2 == 0
                        then chained(i + 1)(n)(v)
                        else chained(i + 1)(n)(w)
            | _ -> chained(i + 1)(n)(last)

let recursive renamed i n last =
    if i == n
    then size(last)
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    let v = w
                    in renamed(i + 1)(n)(v)
            | _ -> renamed(i + 1)(n)(last)

let recursive handedTwice i n last prev =
    if i == n
    then size(last) + size(prev)
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in handedTwice(i + 1)(n)(w)(w)
            | _ -> handedTwice(i + 1)(n)(last)(prev)

let recursive kept i n last acc =
    if i == n
    then last :: acc
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in kept(i + 1)(n)(w)(w :: acc)
            | _ -> acc

let recursive sum xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> sum(rest)(acc + size(x))

let recursive answered i n last =
    if i == n
    then last
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    if i > 4
                    then w
                    else answered(i + 1)(n)(w)
            | _ -> last

let recursive itemsOf i n last sum =
    if i == n
    then sum
    else
        match last with
            | (_s, h :: t) ->
                match h with
                    | Item(s, _) ->
                        let w = (h, t)
                        in itemsOf(i + 1)(n)(w)(sum + Ashes.Text.byteLength(s))
                    | Nothing -> sum
            | _ -> sum + 1000

let recursive orFresh i n last =
    if i == n
    then size(last)
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in orFresh(i + 1)(n)(w)
            | (s, _) ->
                let w = (s, churn(3)([]))
                in orFresh(i + 1)(n)(w)

let recursive rounds k mine cells acc =
    if k == 0
    then acc
    else
        let start = (Ashes.Text.fromInt(k + 98), mine)
        in
            rounds(k - 1)(mine)(cells)(matched(0)(k)(start) :: byTurns(0)(k)(start) :: chained(0)(k)(start) :: renamed(0)(k)(start) :: handedTwice(0)(k)(start)(start) :: sum(kept(0)(k)(start)([]))(0) :: size(answered(0)(k)(start)) :: itemsOf(0)(k)((Nothing, cells))(0) :: orFresh(0)(k)(start) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> Ashes.Text.fromInt(x) + " " + joined(rest)

let mine = churn(5)([])

let cells = items(4)([])

let answers = rounds(7)(mine)(cells)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(answers) + Ashes.Text.fromInt(Ashes.Collection.List.length(mine) + Ashes.Collection.List.length(cells)))
