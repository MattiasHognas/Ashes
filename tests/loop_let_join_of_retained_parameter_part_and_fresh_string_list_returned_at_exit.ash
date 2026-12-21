// expect: 1000 s7;s1;s2;
// A loop's let joins a retained part of its parameter, a list of strings, with a fresh call result; the loop returns its last parameter, which is read after 1,000 further allocations.
let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) -> "s" + Ashes.Text.fromInt(t))(temps)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive walk (drops: List(Int)) (temps: List(Int)) (known: Maybe(List(Str))) =
    match drops with
        | [] -> known
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute(slot :: temps)
            in walk(rest)(temps)(Some(reaches))

let last = walk([7, 8, 9])([1, 2])(None)

let noise = churn(1000)([])

match last with
    | Some(names) ->
        Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Collection.List.foldLeft(given (s) ->
            given (n) -> s + n + ";")("")(names))
    | None -> Ashes.IO.print("none")
