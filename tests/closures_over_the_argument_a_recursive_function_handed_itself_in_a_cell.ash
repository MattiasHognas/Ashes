// expect: 1000 |0:--r2r3 k:--r2r3 |0:none 1:--r2r3 2:--r2r3 |
// A recursive function computes a list and hands it to itself in a cell, and a closure it returns
// reads that argument: in the last step of `lastly`, in every step of `keeps`. The list must outlive
// the closures, which are called after a thousand further allocations.
let compute (temps: List(Int)) =
    Ashes.Collection.List.map(given (t) ->
        if t > 1
        then Some("r" + Ashes.Text.fromInt(t))
        else None)(temps)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive names (reaches: List(Maybe(Str))) =
    match reaches with
        | [] -> ""
        | Some(name) :: rest -> name + names(rest)
        | None :: rest -> "-" + names(rest)

let label (n: Int) = Ashes.Text.fromInt(n) + ":"

let recursive lastly (drops: List(Int)) (known: Maybe(List(Maybe(Str)))) =
    match drops with
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute([0, 1, 2, 3])
            in
                (given (u: Int) -> label(slot + u) + names(reaches)) :: lastly(rest)(Some(reaches))
        | [] ->
            match known with
                | Some(first :: more) ->
                    [given (_u: Int) -> "k:" + names([first]) + names(more)]
                | _ -> []

let recursive keeps (drops: List(Int)) (known: Maybe(List(Maybe(Str)))) =
    match drops with
        | [] -> []
        | slot :: rest ->
            let reaches =
                match known with
                    | Some(found) -> found
                    | None -> compute([0, 1, 2, 3])
            in
                (given (u: Int) ->
                    match known with
                        | Some(kept) -> label(slot + u) + names(kept)
                        | None -> label(slot + u) + "none") :: keeps(rest)(Some(reaches))

let show (fs: List(Int -> Str)) =
    Ashes.Collection.List.foldLeft(given (s) ->
        given (f) -> s + f(0) + " ")("|")(fs)

let fourth = lastly([0])(None)

let fifth = keeps([0, 1, 2])(None)

let noise = churn(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + show(fourth) + show(fifth) + "|")
