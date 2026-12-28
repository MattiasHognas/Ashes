// expect: 0,0,41,1000;1,1,5,1000;4,3,12,1000;233332,166666,100032,1000;233332,166666,100032,1000
// A loop generic in the first part of a pair keeps the pair in the arena, and the pair's list is
// new in some turns: the pair written again around the same list in the others, the new pair handed
// on in one turn of three and the old one in the others, and the old pair shifted into a second
// parameter. Loops of 0, 1, 2 and 100,000 turns, read after 1,000 further allocations.
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let recursive weights rs (acc: Int) =
    match rs with
        | [] -> acc
        | r :: rest -> weights(rest)(acc + weight(r))

let recursive cells n acc =
    if n == 0
    then acc
    else
        cells(n - 1)(Name(Ashes.Text.fromInt(n)) :: acc)

let recursive writtenAgain i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, js) ->
                if i % 3 == 0
                then
                    let w = (r, cells(3)([]))
                    in writtenAgain(i + 1)(n)(w)(sum + 1)
                else writtenAgain(i + 1)(n)((r, js))(sum + weights(js)(0))

let recursive oneInThree i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, js) ->
                let w = (r, cells(2)([]))
                in
                    if i % 3 == 0
                    then oneInThree(i + 1)(n)(w)(sum + 1)
                    else oneInThree(i + 1)(n)(last)(sum + weights(js)(0))

let recursive shifted i n last older sum =
    if i == n
    then
        match (last, older) with
            | ((_, a), (_, c)) -> sum + weights(a)(0) * 10 + weights(c)(0)
    else
        match last with
            | (r, _) ->
                let w = (r, cells(i % 4)([]))
                in shifted(i + 1)(n)(w)(last)(sum + 1)

let numbered (n: Int) =
    (let a = writtenAgain(0)(n)((1, cells(4)([])))(0)
    in
        let b = oneInThree(0)(n)((1, cells(4)([])))(0)
        in
            let c = shifted(0)(n)((1, cells(4)([])))((2, cells(1)([])))(0)
            in
                let noise = churn(1000)([])
                in
                    Ashes.Text.fromInt(a) + "," + Ashes.Text.fromInt(b) + "," + Ashes.Text.fromInt(c) + "," + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))

let named (n: Int) =
    (let a = writtenAgain(0)(n)(("abc", cells(4)([])))(0)
    in
        let b = oneInThree(0)(n)(("abc", cells(4)([])))(0)
        in
            let c = shifted(0)(n)(("abc", cells(4)([])))(("k", cells(1)([])))(0)
            in
                let noise = churn(1000)([])
                in
                    Ashes.Text.fromInt(a) + "," + Ashes.Text.fromInt(b) + "," + Ashes.Text.fromInt(c) + "," + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))

Ashes.IO.print(numbered(0) + ";" + named(1) + ";" + numbered(2) + ";" + named(100000) + ";" + numbered(100000))
