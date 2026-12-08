// expect: 3000
type Frame =
    | slots: List(Int)
    | cached: Maybe(Int)

type Tco =
    | frame: Maybe(Frame)
    | count: Int

let mkState (k: Int) = Tco(frame = Some(Frame(slots = [1, 2, 3], cached = Some(k))), count = k)

let recursive sumSlots (xs: List(Maybe(Int))) (acc: Int) =
    match xs with
        | [] -> acc
        | Some(s) :: rest -> sumSlots(rest)(acc + s)
        | None :: rest -> sumSlots(rest)(acc)

let recursive loop (n: Int) (slots: List(Maybe(Int))) =
    if n == 0
    then sumSlots(slots)(0)
    else
        let state = mkState(n)
        in
            let first =
                match state.frame with
                    | None -> None
                    | Some(frame) ->
                        frame.slots
                        |> Ashes.Collection.List.length
                        |> Some
            in loop(n - 1)(first :: slots)

[]
|> loop(1000)
|> Ashes.Text.fromInt
|> Ashes.IO.print
