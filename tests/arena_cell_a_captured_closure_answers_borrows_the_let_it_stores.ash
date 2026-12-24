// expect: hzmn#hzp1qp1qp9q#p3qp3qp9qp1qp1qp9q|hzmn#hzp1qp1q-p1qx#p3qp3q-p3qxp1qp1q-p1qx|none#-p1qp10qp9qp10q#--p30qp3qp30qp9qp40qp4qp40qp9qp40qp4qp40qp9qp1qp10qp9qp10q|mn#p3qp3q-p4q
type Hold =
    | Hold(Str, Int -> Str)
    | Two(Str, List(Str))

type Out =
    | Out(Hold, Str)
    | Non

let tx i = "p" + Ashes.Text.fromInt(i) + "q"

let both h =
    match h with
        | Hold(s, f) -> s + f(9)
        | Two(s, xs) -> s + Ashes.Text.join("-")(xs)

let recursive chosen (i: Int) (st: Hold) (mk: Int -> Hold) =
    if i == 0
    then
        both(st) + both(mk(4))
    else
        let t = tx(i)
        in
            let r =
                Hold(t)(given (j: Int) -> t + tx(j))
            in
                let pick =
                    given (j: Int) ->
                        if j > 2
                        then r
                        else st
                in
                    let q = pick(i)
                    in chosen(i - 1)(q)(pick)

let recursive inCall (i: Int) (st: Hold) (mk: Int -> Hold) =
    if i == 0
    then
        both(st) + both(mk(4))
    else
        let t = tx(i)
        in
            let r = Two(t)([t, t + "x"])
            in
                let pick =
                    given (j: Int) ->
                        if j > 2
                        then r
                        else st
                in
                    inCall(i - 1)(pick(i))(pick)

let recursive nested (i: Int) (st: Out) (sum: Str) =
    if i == 0
    then
        sum + (match st with
            | Out(h, s) -> both(h) + s
            | Non -> "none")
    else
        let t = tx(i)
        in
            let u = tx(i * 10)
            in
                let r =
                    Out(Hold(t)(given (j: Int) -> u + tx(j)))(u)
                in
                    let pick =
                        given (j: Int) ->
                            if j % 3 == 1
                            then r
                            else st
                    in
                        let q = pick(i)
                        in
                            nested(i - 1)(q)(sum + (match pick(i + 1) with
                                | Out(h, s) -> s + both(h)
                                | Non -> "-"))

let make i st =
    (let t = tx(i)
    in
        let r = Two(t)([t, tx(i + 1)])
        in
            let pick =
                given (j: Int) ->
                    if j > 2
                    then r
                    else st
            in pick(i))

let start loop n =
    loop(n)(Hold("h")(given (j: Int) -> "z"))(given (j: Int) -> Two("m")(["n"]))

Ashes.IO.print(start(chosen)(0) + "#" + start(chosen)(1) + "#" + start(chosen)(5) + "|" + start(inCall)(0) + "#" + start(inCall)(2) + "#" + start(inCall)(5) + "|" + nested(0)(Non)("") + "#" + nested(1)(Non)("") + "#" + nested(5)(Non)("") + "|" + both(["n"]
|> Two("m")
|> make(2)) + "#" + both(["n"]
|> Two("m")
|> make(3)))
