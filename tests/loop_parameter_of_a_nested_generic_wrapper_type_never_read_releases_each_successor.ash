// expect: 2000 1000
// A loop parameter of a nested generic wrapper type (Maybe of a list of Maybe of a list) that the
// loop never reads is handed each iteration's fresh result in a Some, beside an accumulator that
// keeps the same result; the accumulator is read after 1,000 further allocations.
let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) ->
        if t > 1
        then Some([t, t + 1])
        else None)(temps)

let recursive range n acc =
    if n == 0
    then acc
    else range(n - 1)(n :: acc)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let recursive factsOf (drops: List(Int)) (temps: List(Int)) acc (known: Maybe(List(Maybe(List(Int))))) =
    match drops with
        | [] -> acc
        | slot :: rest ->
            let reaches = compute(slot :: temps)
            in factsOf(rest)(temps)(reaches :: acc)(Some(reaches))

let result =
    None |> factsOf(range(1000)([]))([1, 2, 3])([])

let noise = churn(1000)([])

let firstLen =
    match result with
        | (Some(s :: _) :: _) :: _ -> s
        | _ -> 0

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(result) + Ashes.Collection.List.length(noise)) + " " + Ashes.Text.fromInt(firstLen))
