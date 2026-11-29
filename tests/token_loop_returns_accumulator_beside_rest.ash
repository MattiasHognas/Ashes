// expect: 991
// A tokenizer loop returns its accumulated token beside the rest of the text. The tuple's field
// normalization copies the loop's accumulator onto the reference-counted heap, and that copy is
// the field's own: a retain on top of it left one reference per token no one released.
let recursive takeDigits (acc: Str) (text: Str) =
    match Ashes.Text.unconsText(text) with
        | None -> (acc, "")
        | Some((head, tail)) ->
            match Ashes.Text.parseInt(head) with
                | Ok(_) -> takeDigits(acc + head)(tail)
                | Error(_) -> (acc, text)

let recursive rounds (n: Int) (count: Int) =
    if n == 0
    then count
    else
        match takeDigits("")(Ashes.Text.fromInt(n * 1000) + ", rest of input") with
            | (token, rest) -> rounds(n - 1)(count + Ashes.Text.byteLength(token) + Ashes.Text.byteLength(rest))

0
|> rounds(50)
|> Ashes.Text.fromInt
|> Ashes.IO.print
