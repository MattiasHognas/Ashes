// expect: 1000 4010
// A tail-modulo-cons loop whose cells hold the first element of `reaches`, a part of a part of its generic variant parameter on every iteration after the first: the cells are read after the loop and after 1,000 further allocations.
let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) ->
        if t > 1
        then Some([t, t + 1])
        else None)(temps)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)([n] :: acc)

let recursive range n acc =
    if n == 0
    then acc
    else range(n - 1)(n :: acc)

let recursive total (reaches: List(Maybe(List(Int)))) =
    match reaches with
        | [] -> 0
        | Some(slots) :: rest ->
            Ashes.Collection.List.foldLeft(given (a) ->
                given (b) -> a + b)(0)(slots) + total(rest)
        | None :: rest -> 1000 + total(rest)

let recursive factsOf (drops: List(Int)) (temps: List(Int)) (known: Maybe(List(Maybe(List(Int))))) =
    match drops with
        | [] -> []
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute(slot :: temps)
            in
                let first =
                    match reaches with
                        | x :: _ -> x
                        | [] -> None
                in (slot, first) :: factsOf(rest)(temps)(Some(reaches))

let facts =
    factsOf(range(4)([]))([1, 2, 3])(None)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.foldLeft(given (s) ->
    given (f) ->
        match f with
            | (a, b) -> s + a + total([b]))(0)(facts)))
