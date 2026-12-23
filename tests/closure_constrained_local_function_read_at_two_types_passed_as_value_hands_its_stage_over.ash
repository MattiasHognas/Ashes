// expect: 80ab7ab71000zz
// A constrained local function capturing a counted value, passed as a function value, hands
// the closure its evidence entry makes over to the caller, which keeps it instead of a copy.
// The function is read at Int and at Str, so it stays generalized and takes its dictionary.
let textOf (r: (Str, Str)) =
    match r with
        | (z, _) -> z

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let run (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let ap (h: Int -> (Int, Str)) = h(20)
            in
                let first = ap(pairUp)
                in
                    let noise = churn(1000)([])
                    in
                        match (first, ap(pairUp)) with
                            | ((v, t), (w, u)) ->
                                Ashes.Text.fromInt(v + w) + t + u + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + textOf(pairUp("z")))

["ab" + Ashes.Text.fromInt(7), "cd"]
|> run
|> Ashes.IO.print
