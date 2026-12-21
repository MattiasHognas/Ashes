// Each iteration's Map.foldLeft result (its accumulator or a fresh copy holding a map field)
// seeds the next iteration's fold; the final context is read after 1,000 further allocations.
// expect: 2000 2000 u
type Ctx =
    | total: Int
    | byName: MapTree(Str, Str)
    | last: Str

let step (context: Ctx) (name: Str) (value: Str) =
    if Ashes.Text.byteLength(value) > 1
    then context with total = context.total + 1, byName = Ashes.Collection.Map.setStr(name)(value)(context.byName), last = value
    else context

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("w" + Ashes.Text.fromInt(n) :: acc)

let recursive drive map (i: Int) (context: Ctx) =
    if i == 0
    then context
    else
        map
        |> Ashes.Collection.Map.foldLeft(step)(context)
        |> drive(map)(i - 1)

let run (n: Int) =
    (let map =
        Ashes.Collection.Map.empty
        |> Ashes.Collection.Map.setStr("p")("v" + Ashes.Text.fromInt(n))
        |> Ashes.Collection.Map.setStr("q")("w")
        |> Ashes.Collection.Map.setStr("r")("u" + Ashes.Text.fromInt(n))
    in
        let final = drive(map)(1000)(Ctx(total = 0, byName = Ashes.Collection.Map.empty, last = "none" + Ashes.Text.fromInt(n)))
        in
            let _churned = churn(1000)([])
            in
                let p =
                    match Ashes.Collection.Map.getStr("p")(final.byName) with
                        | Some(value) -> Ashes.Text.fromInt(Ashes.Text.byteLength(value) * 1000)
                        | None -> "?"
                in
                    Ashes.Text.fromInt(final.total) + " " + p + " " + (if final.last == "u" + Ashes.Text.fromInt(n)
                    then "u"
                    else "v"))

1
|> run
|> Ashes.IO.print
