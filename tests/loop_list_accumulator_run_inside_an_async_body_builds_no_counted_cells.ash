// expect: 2
// A loop consing onto its list accumulator, called from an async body: the loop may run inside the
// coroutine, whose values live in the task region, so its cells stay in the arena (counted cells
// there were copied out at the call and never released)
let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive findLong (items: List(Str)) (limit: Int) =
    match items with
        | [] -> "none"
        | head :: rest ->
            if Ashes.Text.byteLength(head) > limit
            then head
            else findLong(rest)(limit)

let recursive run (round: Int) (best: Int) =
    if round == 0
    then best
    else
        match findLong(build(12)([]))(1) with
            | found ->
                run(round - 1)(if Ashes.Text.byteLength(found) > best
                then Ashes.Text.byteLength(found)
                else best)

match (let slept = await Ashes.Task.sleep(0)
in run(3000)(0))
|> async
|> Ashes.Task.run with
    | Ok(v) ->
        v
        |> Ashes.Text.fromInt
        |> Ashes.IO.print
    | Error(_e) -> Ashes.IO.print("error")
