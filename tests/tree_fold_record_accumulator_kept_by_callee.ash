// A tree fold over Map.foldLeft whose folder returns its accumulator or a fresh copy holding a map
// field; the result is kept by a callee inside the record it returns, read after 1,000 further
// allocations.
// expect: k7 3 a0!b!c!
type Ctx =
    | names: List(Str)
    | byName: MapTree(Str, Int)

type Holder =
    | kept: Ctx
    | tag: Str

let step (context: Ctx) (name: Str) (value: Int) =
    if value == 0
    then context
    else context with names = name + "!" :: context.names, byName = Ashes.Collection.Map.setStr(name)(value)(context.byName)

let keep (context: Ctx) (i: Int) = Holder(kept = context, tag = "k" + Ashes.Text.fromInt(i))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("y" + Ashes.Text.fromInt(n) :: acc)

let run (i: Int) =
    (let map =
        Ashes.Collection.Map.empty
        |> Ashes.Collection.Map.setStr("a" + Ashes.Text.fromInt(0))(i)
        |> Ashes.Collection.Map.setStr("z")(0)
        |> Ashes.Collection.Map.setStr("b")(i + 1)
        |> Ashes.Collection.Map.setStr("c")(i + 2)
    in
        let seed = Ctx(names = [], byName = Ashes.Collection.Map.setStr("s" + Ashes.Text.fromInt(i))(i)(Ashes.Collection.Map.empty))
        in
            let holder =
                keep(Ashes.Collection.Map.foldLeft(step)(seed)(map))(i)
            in
                let _churned = churn(1000)([])
                in
                    let context = holder.kept
                    in
                        holder.tag + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(context.names)) + " " + Ashes.Text.join("")(Ashes.Collection.List.reverse(context.names)))

7
|> run
|> Ashes.IO.print
