// expect: 9,6,ok,ok|10,7,ok,ok|12,9,ok,ok
import Ashes.IO
import Ashes.Task
import Ashes.Text
import Ashes.Byte
let build n = Ashes.Text.fromInt(n) + "-tail"

let holder n delayMs =
    async(
        let t = Ashes.Text.trim(build(n * 1000) + "  ")
        in
            let raw =
                n
                |> build
                |> Ashes.Byte.fromText
            in
                match await Ashes.Task.sleep(delayMs) with
                    | Ok(_u) -> Ashes.Text.byteLength(t) * 100 + Ashes.Byte.length(raw)
                    | Error(_e) -> 0
    )

let orZero result =
    match result with
        | Ok(v) -> v
        | Error(_e) -> 0

let ended n =
    0
    |> holder(n)
    |> Ashes.Task.run
    |> orZero

let raced n =
    [holder(n)(0), holder(n + 1)(60)]
    |> Ashes.Task.race
    |> Ashes.Task.run
    |> orZero

let reaped n =
    match (let _handle =
        0
        |> holder(n)
        |> Ashes.Task.spawn
    in
        match await Ashes.Task.sleep(5) with
            | Ok(_u) -> "ok"
            | Error(_e) -> "err")
    |> async
    |> Ashes.Task.run with
        | Ok(v) -> v
        | Error(_e) -> "err"

let abandoned n =
    (let _never = holder(n)(0)
    in "ok")

let round n = Ashes.Text.fromInt(ended(n) / 100) + "," + Ashes.Text.fromInt(raced(n) % 100) + "," + reaped(n) + "," + abandoned(n)

Ashes.IO.print(round(1) + "|" + round(12) + "|" + round(1234))
