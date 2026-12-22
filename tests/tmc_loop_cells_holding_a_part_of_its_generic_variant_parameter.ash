// expect: 1000 0:2012 1:2012 2:2012 3:2012
// A tail-modulo-cons loop whose cells hold `reaches`, a part of its generic variant parameter `known` on every iteration after the first: the cells are read after the loop and after 1,000 further allocations.
let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) ->
        if t > 1
        then Some([t, t + 1])
        else None)(temps)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)([n] :: acc)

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
            in (slot, reaches) :: factsOf(rest)(temps)(Some(reaches))

let facts = factsOf([0, 1, 2, 3])([1, 2, 3])(None)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Collection.List.foldLeft(given (s) ->
    given (f) ->
        match f with
            | (a, b) ->
                s + Ashes.Text.fromInt(a) + ":" + Ashes.Text.fromInt(total(b)) + " ")("")(facts))
