// expect: pqr.,qr.,r.
let recursive pick (xs: List(Str)) =
    match xs with
        | [] -> []
        | x :: rest ->
            if x == "skip"
            then pick(rest)
            else
                match pick(rest) with
                    | [] -> [x + "."]
                    | h :: t -> x + h :: h :: t

let kept = pick(["p", "skip", "q", "r"])

kept
|> Ashes.Text.join(",")
|> Ashes.IO.print
