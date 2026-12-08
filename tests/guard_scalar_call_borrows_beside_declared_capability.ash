// expect: 1
// A guard's call returns a scalar and borrows the part the arm hands on. A capability declared in
// the program puts the call's arena restore and reclaim behind live-posts guards; the call is still
// found behind them, so its argument takes no reference that nothing releases.
capability Probe =
    | probeGet : Unit -> Str

provide Probe =
    | probeGet =
        given (probeU) -> "t"

let probeUse : Int -> Str needs {Probe} =
    given (probeN) -> Probe.probeGet(Unit) + Ashes.Text.fromInt(probeN)

let recursive setInt (key: Int) (value: Int) entries =
    match entries with
        | [] -> [(key, value)]
        | (k, v) :: tail ->
            if k == key
            then (key, value) :: tail
            else (k, v) :: setInt(key)(value)(tail)

let recursive lookup (key: Int) (entries: List((Int, List((Int, Int))))) =
    match entries with
        | [] -> None
        | (k, v) :: tail ->
            if k == key
            then Some(v)
            else lookup(key)(tail)

let recursive reduceLoop insts saved knownInts =
    match insts with
        | [] -> Ashes.Collection.List.length(knownInts)
        | inst :: tail ->
            if inst == 3
            then
                let nextInts =
                    match lookup(inst)(saved) with
                        | Some(si) when Ashes.Collection.List.length(si) >= 0 -> si
                        | _ -> []
                in reduceLoop(tail)(saved)(nextInts)
            else
                if inst == 2
                then reduceLoop(tail)((3, knownInts) :: saved)(knownInts)
                else
                    knownInts
                    |> setInt(inst)(inst)
                    |> reduceLoop(tail)(saved)

[]
|> reduceLoop([1, 2, 3])([])
|> Ashes.Text.fromInt
|> Ashes.IO.print
