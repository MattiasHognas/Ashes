// expect: k1q/ k1text1/text2,qtext1text1/text2,q k7text7/text8,qtext6text7/text8,qtext5text5/text6,qtext4text4/text5,qtext3text4/text5,qtext2text2/text3,qtext1text1/text2,qtext1text1/text2,q text1text2/text3,qtext0 quicktext1
import Ashes.Task
type Rec =
    | Rec(Str, List(Str))

let tx i = "text" + Ashes.Text.fromInt(i)

let join xs = Ashes.Text.join(",")(xs)

let show r =
    match r with
        | Rec(a, b) -> a + "/" + join(b)

let run t =
    match Ashes.Task.run(t) with
        | Ok(text) -> text
        | Error(_) -> "failed"

let first (j: Int) = "k" + Ashes.Text.fromInt(j)

let both n =
    async(let recursive go (i: Int) (sum: Str) (st: Rec) (k: Int -> Str) =
        if i == 0
        then sum + k(1) + show(st)
        else
            match await Ashes.Task.sleep(0) with
                | Ok(_) ->
                    let r =
                        Rec(tx(i))([tx(i + 1), "q"])
                    in
                        if i % 3 == 0
                        then go(i - 1)(sum + k(i))(r)(k)
                        else
                            go(i - 1)(sum + k(i))(r)(given (j: Int) -> show(r) + tx(j))
                | Error(_) -> "error"
    in
        go(n)("")(Rec("q")([]))(first))

let part n =
    async(let recursive go (i: Int) (st: Rec) (k: Int -> Str) =
        if i == 0
        then
            match st with
                | Rec(a, _) -> a + k(0)
        else
            match await Ashes.Task.sleep(0) with
                | Ok(_) ->
                    let r =
                        Rec(tx(i))([tx(i + 1), "q"])
                    in
                        go(i - 1)(r)(given (j: Int) -> show(st) + tx(j))
                | Error(_) -> "error"
    in
        go(n)(Rec("q")([]))(first))

let waits n =
    async(let recursive go (i: Int) (st: Rec) (k: Int -> Str) =
        if i == 0
        then k(1) + show(st)
        else
            match await Ashes.Task.sleep(if i < n - 5
            then 2000
            else 0) with
                | Ok(_) ->
                    let r =
                        Rec(tx(i))([tx(i + 1), "q"])
                    in
                        go(i - 1)(r)(given (j: Int) -> show(r))
                | Error(_) -> "error"
    in
        go(n)(Rec("q")([]))(first))

let quick n =
    async(match await Ashes.Task.sleep(3) with
        | Ok(_) -> "quick" + tx(n)
        | Error(_) -> "error")

let raced =
    async(match await Ashes.Task.race([waits(20), quick(1)]) with
        | Ok(text) -> text
        | Error(_) -> "error")

[both(0), both(1), both(7), part(5), raced]
|> Ashes.Collection.List.map(run)
|> Ashes.Text.join(" ")
|> Ashes.IO.print
