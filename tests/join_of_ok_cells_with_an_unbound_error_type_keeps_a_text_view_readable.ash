// expect: re1020!:1000 re1019:1000 re1018!:1000 re1017:1000 re1016!:1000 re1015:1000 re1014!:1000 re1013:1000 re1012!:1000 re1011:1000 re1010!:1000 re1009:1000 re1008!:1000 re1007:1000 re1006!:1000 re1005:1000 re1004!:1000 re1003:1000 re1002!:1000 re1001:1000 
let finishText (suffix: Str) (name: Str) = Ok(name + suffix)

let label (name: Str) (extra: Maybe(Str)) =
    match extra with
        | None -> Ok(name)
        | Some(e) -> finishText(e)(name)

let recursive churn i acc =
    if i == 0
    then acc
    else churn(i - 1)("c" + Ashes.Text.fromInt(i) :: acc)

let viewOf (i: Int) =
    (let backing = Ashes.Byte.fromText("pre" + Ashes.Text.fromInt(i + 1000) + "tail")
    in Ashes.Byte.subView(backing)(1)(6))

let shown result =
    match result with
        | Ok(text) ->
            let junk = churn(1000)([])
            in
                text + ":" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk))
        | Error(message) -> message

let recursive drive i acc =
    if i == 0
    then acc
    else
        let extra =
            if i % 2 == 0
            then Some("!")
            else None
        in
            let result =
                label(viewOf(i))(extra)
            in drive(i - 1)(acc + shown(result) + " ")

""
|> drive(20)
|> Ashes.IO.print
