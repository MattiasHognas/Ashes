// expect: l2os|f3gh,ij|k4|m5no
// A returned closure capturing views of a let-owned call result in several shapes: each closure
// copies what it captures, so the backing can be released when the scope ends.
let id (text: Str) = text + ""

let viewTail (s: Str) =
    match Ashes.Text.unconsText(s) with
        | Some((_h, t)) -> t
        | None -> ""

let inClosure (n: Int) =
    (let s = id("cl" + Ashes.Text.fromInt(n) + "os")
    in
        match Ashes.Text.unconsText(s) with
            | Some((_h, t)) ->
                given (_u: Int) -> t
            | None ->
                given (_u: Int) -> "")

let pairClosure (n: Int) =
    (let s = id("ef" + Ashes.Text.fromInt(n) + "gh")
    in
        match Ashes.Text.unconsText(s) with
            | Some((_h, t)) ->
                let pair = (t, "ij")
                in
                    given (_u: Int) ->
                        match pair with
                            | (a, b) -> a + "," + b
            | None ->
                given (_u: Int) -> "")

let branchClosure (n: Int) =
    (let s = id("jk" + Ashes.Text.fromInt(n))
    in
        let t = viewTail(s)
        in
            if n > 0
            then
                given (_u: Int) -> t
            else
                given (_u: Int) -> "")

let curried (n: Int) =
    (let s = id("lm" + Ashes.Text.fromInt(n) + "no")
    in
        match Ashes.Text.unconsText(s) with
            | Some((_h, t)) ->
                given (_u: Int) ->
                    given (_v: Int) -> t
            | None ->
                given (_u: Int) ->
                    given (_v: Int) -> "")

let a = inClosure(2)

let b = pairClosure(3)

let c = branchClosure(4)

let d = curried(5)

Ashes.IO.print(a(0) + "|" + b(0) + "|" + c(0) + "|" + d(0)(0))
