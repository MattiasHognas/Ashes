// expect: 5,-1,13|3,-1,11|105,-1,513|11,-1,15
let ints i =
    if i % 5 == 4
    then []
    else [i, i + 1, i + 2]

let lists i =
    if i % 5 == 4
    then []
    else [[i, i + 1], [i + 2]]

let fns i =
    if i % 5 == 4
    then []
    else
        [given (k) -> k + i, given (k) -> k * i]

let total js =
    Ashes.Collection.List.foldLeft(given (a) ->
        given (b) -> a + b)(0)(js)

let sum v =
    match v with
        | Some(js) -> total(js)
        | None -> -1

let sumPair v =
    match v with
        | Some((k, js)) -> k * 100 + total(js)
        | None -> -1

let run v =
    match v with
        | Some(f) -> f(10)
        | None -> -1

let tailStep i (st: Maybe(List(Int))) =
    (let w = ints(i)
    in
        match w with
            | _ :: js ->
                let a = Some(js)
                in a
            | [] -> st)

let headStep i (st: Maybe(List(Int))) =
    (let w = lists(i)
    in
        match w with
            | h :: _ ->
                let a = Some(h)
                in a
            | [] -> st)

let pairStep i (st: Maybe((Int, List(Int)))) =
    (let w = ints(i)
    in
        match w with
            | j :: js ->
                let a = Some((j, js))
                in a
            | [] -> st)

let fnStep i (st: Maybe(Int -> Int)) =
    (let w = fns(i)
    in
        match w with
            | f :: _ ->
                let a = Some(f)
                in a
            | [] -> st)

let recursive loop step i n st =
    if i == n
    then st
    else
        st
        |> step(i)
        |> loop(step)(i + 1)(n)

let three show step =
    Ashes.Text.fromInt(None
    |> step(1)
    |> show) + "," + Ashes.Text.fromInt(None
    |> step(4)
    |> show) + "," + Ashes.Text.fromInt(None
    |> loop(step)(0)(6)
    |> show)

Ashes.IO.print(three(sum)(tailStep) + "|" + three(sum)(headStep) + "|" + three(sumPair)(pairStep) + "|" + three(run)(fnStep))
