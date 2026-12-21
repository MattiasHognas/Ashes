// expect: b2/a1:|b2/a1:|2000
let recursive build cases acc =
    match cases with
        | [] -> acc
        | (pattern, guard) :: rest -> build(rest)((pattern, guard) :: acc)

let recursive names xs =
    match xs with
        | [] -> ""
        | (name, _) :: rest ->
            match rest with
                | [] -> name
                | _ -> names(rest) + "/" + name

let labeller cases =
    (let expanded = build(cases)([])
    in
        given (suffix) -> names(expanded) + suffix)

let thunk f x =
    given (_u) -> f(x)

let recursive churn (n: Int) acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let fresh (n: Int) = [("b" + Ashes.Text.fromInt(n + 1), n + 1), ("a" + Ashes.Text.fromInt(n), n)]

let label (n: Int) =
    labeller(fresh(n))(":")

let kept = label(1)

let again =
    labeller(fresh(1))(":")

let noise = churn(1000)([]) + churn(1000)([])

kept + "|" + again + "|" + Ashes.Text.fromInt(noise) |> Ashes.IO.print
