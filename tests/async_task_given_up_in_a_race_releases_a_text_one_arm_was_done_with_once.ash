// A text one arm releases before its await and the other arm reads: a task that lost a race while the first arm waited does not release it again.
// expect: text2!text1|slow|text2!text1|text2!text1|text50!|slow|text3text3
import Ashes.Task
let tx (i: Int) = "text" + Ashes.Text.fromInt(i)

let run t =
    match Ashes.Task.run(t) with
        | Ok(s) -> s
        | Error(_) -> "error"

let slow (n: Int) =
    async(match await Ashes.Task.sleep(n) with
        | Ok(_) -> "slow"
        | Error(_) -> "error")

let looping (n: Int) =
    async(let recursive go (i: Int) (s: Str) =
        if i == 0
        then s
        else
            let t = tx(i)
            in
                if i % 2 == 0
                then
                    let q = t + "!"
                    in
                        match await Ashes.Task.sleep(0) with
                            | Error(_) -> q
                            | Ok(_) -> go(i - 1)(q)
                else go(i - 1)(s + t)
    in go(n)(""))

let once (n: Int) (delay: Int) =
    async(let t = tx(n)
    in
        if n % 2 == 0
        then
            let q = t + "!"
            in
                match await Ashes.Task.sleep(delay) with
                    | Error(_) -> q
                    | Ok(_) -> q
        else t + t)

Ashes.IO.print(run(looping(4)) + "|" + run(Ashes.Task.race([slow(0), looping(50)])) + "|" + run(Ashes.Task.race([looping(4), looping(3)])) + "|" + run(Ashes.Task.race([looping(5), slow(20), looping(7)])) + "|" + run(once(50)(0)) + "|" + run(Ashes.Task.race([slow(0), once(50)(50)])) + "|" + run(once(3)(0)))
