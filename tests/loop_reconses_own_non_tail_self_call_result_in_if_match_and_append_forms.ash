// expect: p,q,r. p,q,q,r.,r. p,q,r. 11000
import Ashes.Collection.List.append as appendList
let recursive pick (xs: List(Str)) =
    match xs with
        | [] -> []
        | x :: rest ->
            match x == "skip" with
                | true -> pick(rest)
                | false ->
                    match pick(rest) with
                        | [] -> [x + "."]
                        | h :: t -> x :: h :: t

let recursive pickAppend (xs: List(Str)) =
    match xs with
        | [] -> []
        | x :: rest ->
            if x == "skip"
            then pickAppend(rest)
            else
                match pickAppend(rest) with
                    | [] -> [x + "."]
                    | h :: t -> appendList([x, h])(h :: t)

let recursive pickElse (xs: List(Str)) =
    match xs with
        | [] -> []
        | x :: rest ->
            if x != "skip"
            then
                match pickElse(rest) with
                    | [] -> [x + "."]
                    | h :: t -> x :: h :: t
            else pickElse(rest)

let recursive churn n acc =
    if n == 0
    then acc
    else
        let s = "a" + Ashes.Text.fromInt(n)
        in
            churn(n - 1)(acc + Ashes.Collection.List.length(pick([s, "skip", "b", "c"])) + Ashes.Collection.List.length(pickAppend([s, "skip", "b", "c"])) + Ashes.Collection.List.length(pickElse([s, "skip", "b", "c"])))

let kept = pick(["p", "skip", "q", "r"])

let keptAppend = pickAppend(["p", "skip", "q", "r"])

let keptElse = pickElse(["p", "skip", "q", "r"])

let total = churn(1000)(0)

Ashes.IO.print(Ashes.Text.join(",")(kept) + " " + Ashes.Text.join(",")(keptAppend) + " " + Ashes.Text.join(",")(keptElse) + " " + Ashes.Text.fromInt(total))
