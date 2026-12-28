// expect: s2005t2006 1000
// A loop's string list parameter is replaced by a let joining fresh calls' results with a literal
// over a head the match rebinds under the parameter's name; read after 1,000 further allocations.
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)([n] :: acc)

let recursive range n acc =
    if n == 0
    then acc
    else range(n - 1)(n :: acc)

let label (n: Int) = ["s" + Ashes.Text.fromInt(n), "t" + Ashes.Text.fromInt(n + 1)]

let recursive joined (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: rest -> x + joined(rest)

let recursive walk (drops: List(Int)) (known: List(Str)) =
    match drops with
        | [] -> known
        | slot :: rest ->
            let next =
                match known with
                    | [] -> label(slot)
                    | known :: _ ->
                        if slot % 2 == 0
                        then label(slot + Ashes.Text.byteLength(known))
                        else [known]
            in walk(rest)(next)

let result =
    walk(range(2000)([]))(["a"])

let noise = churn(1000)([])

Ashes.IO.print(joined(result) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
