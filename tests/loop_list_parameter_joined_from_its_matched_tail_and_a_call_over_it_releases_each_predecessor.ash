// expect: 1000 988, 1000 100,101,102, 988,
// A loop list parameter is replaced each iteration by a let join: a fresh call's list when it is
// empty, a filter over it, the tail a pattern matched out of it, or itself. The successor and the
// parameter's own first value are read after the loop and 1,000 further allocations.
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)([n] :: acc)

let recursive range n acc =
    if n == 0
    then acc
    else range(n - 1)(n :: acc)

let fresh (n: Int) = [Ashes.Text.fromInt(n), Ashes.Text.fromInt(n + 1), Ashes.Text.fromInt(n + 2)]

let recursive joinAll (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + joinAll(rest)

let tailOr (xs: List(Str)) =
    match xs with
        | [] -> xs
        | _ :: t -> t

let recursive walk (drops: List(Int)) (known: List(Str)) (seen: List(List(Str))) =
    match drops with
        | [] -> (known, seen)
        | slot :: rest ->
            let next =
                match known with
                    | [] -> fresh(slot)
                    | _ :: tail ->
                        if slot % 3 == 0
                        then
                            Ashes.Collection.List.filter(given (s) -> Ashes.Text.byteLength(s) > 0)(known)
                        else
                            if slot % 5 == 0
                            then tail
                            else known
            in walk(rest)(next)(tailOr(known) :: seen)

let shared = fresh(100)

let result =
    walk(range(1000)([]))(shared)([])

let noise = churn(1000)([])

match result with
    | (k, s) ->
        Ashes.IO.print(Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + joinAll(k) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(s)) + " " + joinAll(shared) + " " + (match s with
            | [] -> "-"
            | h :: _ -> joinAll(h)))
