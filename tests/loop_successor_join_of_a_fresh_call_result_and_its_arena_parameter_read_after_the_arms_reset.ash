// expect: 1000 2012 6036
// A loop's let joins a fresh call result with its arena parameter and hands the join on as the parameter: the call result's arena copy is read after the arm resets its windows, on later iterations and after 1,000 further allocations.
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

let recursive factsOf (drops: List(Int)) (temps: List(Int)) (known: List(Maybe(List(Int)))) acc =
    match drops with
        | [] -> (known, acc)
        | slot :: rest ->
            let reaches =
                match known with
                    | [] -> compute(slot :: temps)
                    | _ -> known
            in factsOf(rest)(temps)(reaches)(total(reaches) + acc)

let result =
    factsOf(range(3)([]))([1, 2, 3])([])(0)

let noise = churn(1000)([])

match result with
    | (k, a) ->
        Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Text.fromInt(total(k)) + " " + Ashes.Text.fromInt(a))
