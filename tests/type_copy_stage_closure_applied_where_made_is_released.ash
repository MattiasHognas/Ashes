// expect: 2
let recursive build cases acc =
    match cases with
        | [] -> acc
        | (pattern, guard) :: rest -> build(rest)((pattern, guard) :: acc)

let counter cases =
    (let expanded = build(cases)([])
    in
        given (extra) -> Ashes.Collection.List.length(expanded) + extra)

1
|> counter([("a" + Ashes.Text.fromInt(1), 0)])
|> Ashes.IO.print
