// expect: 1000 11,55,66,|11,55,66,|11,55,66,|11,55,66,|
// A loop's let joins a retained part of its parameter with a fresh call result, a list of lists; every iteration's value is kept in the accumulator and read after 1,000 further allocations.
let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) -> [t, t * 10])(temps)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)([n, n] :: acc)

let recursive render (rows: List(List(Int))) =
    match rows with
        | [] -> ""
        | row :: rest ->
            Ashes.Text.fromInt(Ashes.Collection.List.foldLeft(given (a) ->
                given (b) -> a + b)(0)(row)) + "," + render(rest)

let recursive gather (drops: List(Int)) (temps: List(Int)) (known: Maybe(List(List(Int)))) (kept: List(List(List(Int)))) =
    match drops with
        | [] -> kept
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute(slot :: temps)
            in gather(rest)(temps)(Some(reaches))(reaches :: kept)

let kept = gather([1, 2, 3, 4])([5, 6])(None)([])

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Collection.List.foldLeft(given (s) ->
    given (rows) -> s + render(rows) + "|")("")(kept))
