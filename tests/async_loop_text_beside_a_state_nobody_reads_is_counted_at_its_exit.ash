// A text an async helper's loop adds up beside a state the body never reads: the text is a counted value from the loop's entry to its exit, where the result still names it.
// expect: text3text2text1|text2text1/text2text1|state2text2state1text1|text1
import Ashes.Task
type Hold =
    | Hold(Str, Int -> Str)

let tx (i: Int) = "text" + Ashes.Text.fromInt(i)

let run t =
    match Ashes.Task.run(t) with
        | Ok(s) -> s
        | Error(_) -> "error"

let unread (n: Int) =
    async(let recursive go (i: Int) (sum: Str) (st: Hold) =
        if i == 0
        then sum
        else
            match await Ashes.Task.sleep(0) with
                | Error(_) -> "error"
                | Ok(_) ->
                    (given (j: Int) -> "s")
                    |> Hold("")
                    |> go(i - 1)(sum + tx(i))
    in
        (given (j: Int) -> "")
        |> Hold("")
        |> go(n)(""))

let listed (n: Int) =
    async(let recursive go (i: Int) (sum: Str) (st: Hold) =
        if i == 0
        then Ashes.Text.join("/")([sum, sum])
        else
            match await Ashes.Task.sleep(0) with
                | Error(_) -> "error"
                | Ok(_) ->
                    let t = tx(i)
                    in
                        let r =
                            Hold(t)(given (j: Int) -> t)
                        in go(i - 1)(sum + tx(i))(r)
    in
        (given (j: Int) -> "")
        |> Hold("")
        |> go(n)(""))

let readBeforeTheCall (n: Int) =
    async(let recursive go (i: Int) (sum: Str) (st: Hold) =
        if i == 0
        then sum
        else
            match await Ashes.Task.sleep(0) with
                | Error(_) -> "error"
                | Ok(_) ->
                    let t = tx(i)
                    in
                        let r =
                            Hold(t)(given (j: Int) -> "state" + Ashes.Text.fromInt(j) + t)
                        in
                            go(i - 1)(sum + (match r with
                                | Hold(_, f) -> f(i)))(r)
    in
        (given (j: Int) -> "")
        |> Hold("")
        |> go(n)(""))

Ashes.IO.print(run(unread(3)) + "|" + run(listed(2)) + "|" + run(readBeforeTheCall(2)) + "|" + run(unread(1)))
