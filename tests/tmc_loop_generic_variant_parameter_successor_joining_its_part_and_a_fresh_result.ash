// expect: 1000 0:4 1:6 2:8 3:10
// A tail-modulo-cons loop hands a generic variant parameter `Some(reaches)` to itself, where `reaches` joins a part of the parameter with a fresh call result; the cells hold only counts, read after 1,000 further allocations.
let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) ->
        if t > 1
        then Some([t, t + 1])
        else None)(temps)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)([n] :: acc)

let recursive reachingCount slot (reaches: List(Maybe(List(Int)))) =
    match reaches with
        | [] -> 0
        | Some(slots) :: rest -> Ashes.Collection.List.length(slots) + slot + reachingCount(slot)(rest)
        | None :: rest -> reachingCount(slot)(rest)

let recursive factsOf (drops: List(Int)) (temps: List(Int)) (known: Maybe(List(Maybe(List(Int))))) =
    match drops with
        | [] -> []
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute(slot :: temps)
            in (slot, reachingCount(slot)(reaches)) :: factsOf(rest)(temps)(Some(reaches))

let facts = factsOf([0, 1, 2, 3])([1, 2, 3])(None)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Collection.List.foldLeft(given (s) ->
    given (f) ->
        match f with
            | (a, b) -> s + Ashes.Text.fromInt(a) + ":" + Ashes.Text.fromInt(b) + " ")("")(facts))
