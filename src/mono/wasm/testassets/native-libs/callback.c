int invoke_callback(int (*callback)(int), int value)
{
    return callback(value);
}
